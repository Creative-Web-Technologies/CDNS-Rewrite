using Cdns.Application.Auth;
using Cdns.Application.Email;
using Cdns.Application.Features.Signup;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Entities.MemberSignupTables;
using Cdns.Infrastructure.Email;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Cdns.Infrastructure.Services;
using Cdns.Infrastructure.Services.Activity;
using Cdns.Infrastructure.Services.Auth;
using Cdns.Infrastructure.Tests.Activity;
using Cdns.Infrastructure.Tests.AuthLimits;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Cdns.Infrastructure.Tests.Email;

/// <summary>
/// Signup and forgot-password with a fake mail service. EF InMemory only (no database server),
/// and the TIN check (a SQL function) is replaced through the test seam.
/// </summary>
public class AuthEmailFlowTests
{
    private const string Tin = "123456789";
    private const string Email = "jane.doe@example.com";

    private readonly ManualClock _clock = new();
    private readonly IMemoryCache _cache = TestCache.Create();
    private readonly OtpChallengeStore _otp;
    private readonly SignupPassStore _passes;
    private readonly AuthTicketStore _tickets;

    public AuthEmailFlowTests()
    {
        _otp = new OtpChallengeStore(_cache, _clock);
        _passes = new SignupPassStore(_cache, _clock);
        _tickets = new AuthTicketStore(_cache, _clock);
    }

    private sealed class TinOkSignupService(
        CdnsDbContext db, IMailService mail, OtpChallengeStore otp, SignupPassStore passes, AuthTicketStore tickets,
        ILogger<SignupService>? log = null, IAuthResultIssuer? issuer = null, IMemberActivityLogger? activity = null)
        : SignupService(db, new Pbkdf2PasswordHasher(), issuer ?? new LockoutTestKit.StubIssuer(), mail, otp, passes, tickets,
            log ?? NullLogger<SignupService>.Instance, activity ?? ActivityTestDoubles.RealLogger(db))
    {
        protected override Task<int> GetTinStatusAsync(string tin) => Task.FromResult(1);
    }

    private RegisterRequest Request() => new()
    {
        Tin = Tin,
        FirstName = "Jane",
        LastName = "Doe",
        Email = Email,
        Mobile = "0771234567",
        Nic = "123456789V",
        Designation = "Clerk",
        AgreeToTerms = true,
        SignupPass = _passes.Issue(Tin)
    };

    // ── Signup ───────────────────────────────────────────────────────────

    [Fact]
    public async Task Signup_SendFails_ReturnsEmailSendFailed_RemovesOnlyItsOwnRow_NoCooldown()
    {
        using var db = TestHelpers.CreateDb(nameof(Signup_SendFails_ReturnsEmailSendFailed_RemovesOnlyItsOwnRow_NoCooldown));
        // An earlier signup session for the same email, and an unrelated one.
        db.TemporaryMembers.Add(new TemporaryMember { Email = Email, SignupTokenHash = "earlier-session", CreatedDateTime = DateTimeOffset.UtcNow });
        db.TemporaryMembers.Add(new TemporaryMember { Email = "other@example.com", SignupTokenHash = "other-session", CreatedDateTime = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        var mail = new FakeMailService(result: false);
        var response = await new TinOkSignupService(db, mail, _otp, _passes, _tickets).RegisterAsync(Request());

        Assert.False(response.Success);
        Assert.Equal("EmailSendFailed", response.Code);
        Assert.Equal(string.Empty, response.TempSignupToken);
        Assert.Single(mail.Sent);

        var rows = await db.TemporaryMembers.AsNoTracking().OrderBy(t => t.SignupTokenHash).ToListAsync();
        Assert.Equal(["earlier-session", "other-session"], rows.Select(r => r.SignupTokenHash));
        Assert.True(rows.Single(r => r.SignupTokenHash == "earlier-session").IsDeleted); // soft-deleted as before
        Assert.False(rows.Single(r => r.SignupTokenHash == "other-session").IsDeleted);  // untouched

        // The cooldown did not start: the user may ask again at once.
        Assert.True(_otp.TryRecordSend(AuthCacheKeys.SignupSends(Email)).Allowed);
    }

    [Fact]
    public async Task Signup_FiveFailedSends_DoNotUseUpTheHourlyCap()
    {
        using var db = TestHelpers.CreateDb(nameof(Signup_FiveFailedSends_DoNotUseUpTheHourlyCap));
        var service = new TinOkSignupService(db, new FakeMailService(result: false), _otp, _passes, _tickets);

        for (var i = 0; i < 5; i++)
            Assert.Equal("EmailSendFailed", (await service.RegisterAsync(Request())).Code);

        var permit = _otp.TryRecordSend(AuthCacheKeys.SignupSends(Email));
        Assert.True(permit.Allowed);
        Assert.Empty(await db.TemporaryMembers.Where(t => !t.IsDeleted).ToListAsync());
    }

    [Fact]
    public async Task Signup_SendSucceeds_KeepsRow_StartsCooldown_SendsTheCode()
    {
        using var db = TestHelpers.CreateDb(nameof(Signup_SendSucceeds_KeepsRow_StartsCooldown_SendsTheCode));
        var mail = new FakeMailService(result: true);

        var response = await new TinOkSignupService(db, mail, _otp, _passes, _tickets).RegisterAsync(Request());

        Assert.True(response.Success);
        var row = await db.TemporaryMembers.SingleAsync(t => t.SignupTokenHash == SecretToken.Hash(response.TempSignupToken));
        var message = Assert.Single(mail.Sent);
        Assert.Equal(AuthEmailTemplates.SignupOtpType, message.Type);
        Assert.Equal([Email], message.To);
        Assert.Null(row.OneTimePassword); // the code is in the email, not the database
        Assert.Contains(mail.Code, message.HtmlBody);
        Assert.Equal(OtpCheckResult.Valid, _otp.Check(AuthCacheKeys.SignupOtp(SecretToken.Hash(response.TempSignupToken)!), mail.Code, consume: false));
        Assert.False(_otp.TryRecordSend(AuthCacheKeys.SignupSends(Email)).Allowed);
    }

    [Theory]
    [InlineData("Cle\0rk")]
    [InlineData("Senior\tClerk")]
    public async Task Signup_DesignationWithAControlCharacter_IsRefused_AndNothingIsSavedOrSent(string designation)
    {
        using var db = TestHelpers.CreateDb(ActivityTestDoubles.NewDbName());
        var mail = new FakeMailService(result: true);
        var request = Request();
        request.Designation = designation;

        var response = await new TinOkSignupService(db, mail, _otp, _passes, _tickets).RegisterAsync(request);

        Assert.False(response.Success);
        Assert.Equal(("InvalidDesignation", "designation"), (response.Code, response.Field));
        Assert.Empty(db.TemporaryMembers);
        Assert.Empty(mail.Sent);
    }

    // ── Signup: verify the code, then set the password ───────────────────

    private const string NewPassword = "NewPass#123";

    private static VerifyOtpRequest Verify(string token, string code) => new() { TempSignupToken = token, Otp = code };
    private static SetPasswordRequest SetPassword(string token) => new() { TempSignupToken = token, Password = NewPassword };
    private static string Wrong(string code) => code == "111111" ? "222222" : "111111";

    [Fact]
    public async Task Signup_FromStartToFinish_CreatesTheAccountOnce_AndNeverSavesTheCode()
    {
        using var db = TestHelpers.CreateDb(ActivityTestDoubles.NewDbName());
        var mail = new FakeMailService(result: true);
        var service = new TinOkSignupService(db, mail, _otp, _passes, _tickets);

        var token = (await service.RegisterAsync(Request())).TempSignupToken;
        Assert.IsType<SignupVerifyOtpResult.InvalidToken>(await service.VerifyOtpAsync(Verify(token, Wrong(mail.Code))));
        Assert.IsType<SignupVerifyOtpResult.Success>(await service.VerifyOtpAsync(Verify(token, mail.Code)));
        Assert.Null((await db.TemporaryMembers.AsNoTracking().SingleAsync()).OneTimePassword);

        Assert.IsType<SignupSetPasswordResult.Success>(await service.SetPasswordAsync(SetPassword(token)));
        Assert.IsType<SignupSetPasswordResult.InvalidToken>(await service.SetPasswordAsync(SetPassword(token))); // single use

        var user = await db.MemberUsers.AsNoTracking().SingleAsync();
        Assert.Equal(Email, user.UserName);
        Assert.Equal(0, user.ActivationCode);
        Assert.False(user.IsActiveOtp); // sign-in codes start off
        Assert.True(new Pbkdf2PasswordHasher().Verify(NewPassword, user.Password, user.PasswordSalt));
        Assert.Empty(await db.TemporaryMembers.ToListAsync());

        // One history row for the whole signup, with nothing in it that identifies the person.
        var row = Assert.Single(await db.MemberActivityLogs.AsNoTracking().ToListAsync());
        Assert.Equal("SignupCompleted", row.Activity);
        Assert.Equal(user.MemberId, row.MemberId);
        Assert.Equal("SignupService.SetPasswordAsync", row.StoredProcedureName);
        Assert.Equal("{}", row.ActivityJson); // no request here, so no IP or browser, and nothing else
    }

    private sealed class FailingIssuer : IAuthResultIssuer
    {
        public Task<string> IssueAsync(long memberId, string userName, CancellationToken ct = default) =>
            throw new InvalidOperationException("session not saved");
    }

    [Fact]
    public async Task Signup_IsRecorded_EvenWhenTheSessionCannotBeCreated()
    {
        using var db = TestHelpers.CreateDb(ActivityTestDoubles.NewDbName());
        var mail = new FakeMailService(result: true);
        var service = new TinOkSignupService(db, mail, _otp, _passes, _tickets, issuer: new FailingIssuer());
        var token = (await service.RegisterAsync(Request())).TempSignupToken;
        await service.VerifyOtpAsync(Verify(token, mail.Code));

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.SetPasswordAsync(SetPassword(token)));

        Assert.Single(await db.MemberUsers.AsNoTracking().ToListAsync()); // the account exists
        Assert.Equal("SignupCompleted", Assert.Single(await db.MemberActivityLogs.AsNoTracking().ToListAsync()).Activity);
    }

    [Fact]
    public async Task Signup_WhenTheHistoryCannotBeWritten_StillSucceeds()
    {
        using var db = TestHelpers.CreateDb(ActivityTestDoubles.NewDbName());
        var mail = new FakeMailService(result: true);
        var broken = new MemberActivityLogger(new ThrowingScopeFactory(), new HttpContextAccessor(),
            NullLogger<MemberActivityLogger>.Instance, _clock);
        var service = new TinOkSignupService(db, mail, _otp, _passes, _tickets, activity: broken);
        var token = (await service.RegisterAsync(Request())).TempSignupToken;
        await service.VerifyOtpAsync(Verify(token, mail.Code));

        Assert.IsType<SignupSetPasswordResult.Success>(await service.SetPasswordAsync(SetPassword(token)));
        Assert.Empty(await db.MemberActivityLogs.ToListAsync());
    }

    [Theory]
    [InlineData(null)] // as new rows are
    [InlineData(0)]    // the old "verified" mark no longer counts
    public async Task SetPassword_WithoutAVerifiedCode_IsRefused(int? storedValue)
    {
        using var db = TestHelpers.CreateDb(ActivityTestDoubles.NewDbName());
        var mail = new FakeMailService(result: true);
        var service = new TinOkSignupService(db, mail, _otp, _passes, _tickets);
        var token = (await service.RegisterAsync(Request())).TempSignupToken;
        (await db.TemporaryMembers.SingleAsync()).OneTimePassword = storedValue;
        await db.SaveChangesAsync();

        Assert.IsType<SignupSetPasswordResult.InvalidToken>(await service.SetPasswordAsync(SetPassword(token)));
        await service.VerifyOtpAsync(Verify(token, Wrong(mail.Code)));
        Assert.IsType<SignupSetPasswordResult.InvalidToken>(await service.SetPasswordAsync(SetPassword(token)));

        Assert.Empty(await db.MemberUsers.ToListAsync());
        Assert.Empty(await db.MemberActivityLogs.ToListAsync());
    }

    [Fact]
    public async Task SetPassword_AfterTheTicketExpires_IsRefused()
    {
        using var db = TestHelpers.CreateDb(ActivityTestDoubles.NewDbName());
        var mail = new FakeMailService(result: true);
        var service = new TinOkSignupService(db, mail, _otp, _passes, _tickets);
        var token = (await service.RegisterAsync(Request())).TempSignupToken;
        Assert.IsType<SignupVerifyOtpResult.Success>(await service.VerifyOtpAsync(Verify(token, mail.Code)));

        _clock.Advance(SignupService.VerifiedLifetime);

        Assert.IsType<SignupSetPasswordResult.InvalidToken>(await service.SetPasswordAsync(SetPassword(token)));
        Assert.Empty(await db.MemberUsers.ToListAsync());
    }

    [Fact]
    public async Task Resend_EndsTheOlderSession_EvenWhenItWasVerified()
    {
        using var db = TestHelpers.CreateDb(ActivityTestDoubles.NewDbName());
        var mail = new FakeMailService(result: true);
        var service = new TinOkSignupService(db, mail, _otp, _passes, _tickets);
        var older = (await service.RegisterAsync(Request())).TempSignupToken;
        await service.VerifyOtpAsync(Verify(older, mail.Code));
        _clock.Advance(OtpChallengeStore.ResendCooldown);

        var newer = (await service.RegisterAsync(Request())).TempSignupToken;

        Assert.IsType<SignupSetPasswordResult.InvalidToken>(await service.SetPasswordAsync(SetPassword(older)));
        Assert.IsType<SignupVerifyOtpResult.Success>(await service.VerifyOtpAsync(Verify(newer, mail.Code)));
        Assert.All(await db.TemporaryMembers.AsNoTracking().ToListAsync(), row => Assert.Null(row.OneTimePassword));
    }

    [Theory]
    [InlineData("Development", true)]
    [InlineData("Production", false)]
    public async Task Signup_WhenTheMailServerRefusesTheAddress_ContinuesOnlyInDevelopment(string environment, bool continues)
    {
        using var db = TestHelpers.CreateDb(ActivityTestDoubles.NewDbName());
        var log = new ListLogger<MailService>();
        var smtp = new SmtpOptions { Enabled = true, Host = "smtp.example.test", FromAddress = "noreply@example.test" };
        var mail = new MailService(Options.Create(smtp), new FakeSmtpTransport { Throw = new InvalidOperationException() },
            new TestEnvironment(environment), log, new SmtpOptionsValidator());
        var service = new TinOkSignupService(db, mail, _otp, _passes, _tickets);

        var response = await service.RegisterAsync(Request());

        Assert.Equal(continues, response.Success);
        if (!continues)
        {
            Assert.Equal("EmailSendFailed", response.Code);
            return;
        }
        var printed = System.Text.RegularExpressions.Regex.Match(log.All, @"\b\d{6}\b").Value; // from the terminal
        Assert.IsType<SignupVerifyOtpResult.Success>(await service.VerifyOtpAsync(Verify(response.TempSignupToken, printed)));
        Assert.IsType<SignupSetPasswordResult.Success>(await service.SetPasswordAsync(SetPassword(response.TempSignupToken)));
    }

    /// <summary>What someone who can read the database has: the stored value, while the real person signs up.</summary>
    [Fact]
    public async Task Signup_TheStoredValueCannotFinishIt_EvenAfterTheRealPersonVerified()
    {
        using var db = TestHelpers.CreateDb(ActivityTestDoubles.NewDbName());
        var mail = new FakeMailService(result: true);
        var service = new TinOkSignupService(db, mail, _otp, _passes, _tickets);
        var token = (await service.RegisterAsync(Request())).TempSignupToken;
        var stored = (await db.TemporaryMembers.AsNoTracking().SingleAsync()).SignupTokenHash!;

        Assert.NotEqual(token, stored);
        Assert.Equal(SecretToken.Hash(token), stored);
        Assert.IsType<SignupVerifyOtpResult.InvalidToken>(await service.VerifyOtpAsync(Verify(stored, mail.Code)));
        Assert.IsType<SignupVerifyOtpResult.Success>(await service.VerifyOtpAsync(Verify(token, mail.Code)));
        Assert.IsType<SignupSetPasswordResult.InvalidToken>(await service.SetPasswordAsync(SetPassword(stored)));
        Assert.Empty(await db.MemberUsers.ToListAsync());

        Assert.IsType<SignupSetPasswordResult.Success>(await service.SetPasswordAsync(SetPassword(token)));
    }

    /// <summary>A row from before tokens were hashed holds the token itself. It must not work.</summary>
    [Fact]
    public async Task Signup_ARowThatStillHoldsARawToken_IsRefused()
    {
        using var db = TestHelpers.CreateDb(ActivityTestDoubles.NewDbName());
        var raw = Guid.NewGuid().ToString();
        db.TemporaryMembers.Add(new TemporaryMember { Email = Email, SignupTokenHash = raw, CreatedDateTime = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();
        // Even with a live code and a verified ticket, under either form of the key.
        var service = new TinOkSignupService(db, new FakeMailService(result: true), _otp, _passes, _tickets);
        foreach (var key in new[] { raw, SecretToken.Hash(raw)! })
        {
            var code = _otp.Issue(AuthCacheKeys.SignupOtp(key)).ToString();
            Assert.IsType<SignupVerifyOtpResult.InvalidToken>(await service.VerifyOtpAsync(Verify(raw, code)));
            _tickets.Grant(AuthTicketStore.SignupVerified, key, Email, SignupService.VerifiedLifetime);
            Assert.IsType<SignupSetPasswordResult.InvalidToken>(await service.SetPasswordAsync(SetPassword(raw)));
        }

        Assert.Empty(await db.MemberUsers.ToListAsync());
    }

    // ── Signup: the token is never logged ────────────────────────────────

    /// <summary>Reports a failed send after removing the new row behind the service's back, so its own removal fails.</summary>
    private sealed class RowRemovingMail(string dbName) : IMailService
    {
        public async Task<MailSendResult> SendEmailAsync(EmailMessage message, CancellationToken ct = default)
        {
            using var other = TestHelpers.CreateDb(dbName);
            var row = await other.TemporaryMembers.SingleAsync(t => !t.IsDeleted, ct);
            other.TemporaryMembers.Remove(row);
            await other.SaveChangesAsync(ct);
            return MailSendResult.Failure("TestFailure");
        }
    }

    [Fact]
    public async Task Signup_NoLogLineHoldsAnyPartOfAToken_OrTheCode()
    {
        var log = new ListLogger<SignupService>();
        var mail = new FakeMailService(result: true);
        using var db = TestHelpers.CreateDb(ActivityTestDoubles.NewDbName());
        var service = new TinOkSignupService(db, mail, _otp, _passes, _tickets, log);

        // Every path that logs: sent, wrong code, unverified, resend, old token, verified, finished.
        var first = (await service.RegisterAsync(Request())).TempSignupToken;
        var firstCode = mail.Code;
        var firstRow = (await db.TemporaryMembers.AsNoTracking().SingleAsync()).TemporaryMemberId;
        await service.VerifyOtpAsync(Verify(first, Wrong(firstCode)));
        await service.SetPasswordAsync(SetPassword(first));
        _clock.Advance(OtpChallengeStore.ResendCooldown);
        var second = (await service.RegisterAsync(Request())).TempSignupToken;
        await service.VerifyOtpAsync(Verify(first, firstCode));
        await service.VerifyOtpAsync(Verify(second, mail.Code));
        Assert.IsType<SignupSetPasswordResult.Success>(await service.SetPasswordAsync(SetPassword(second)));

        // A verified session whose row is gone, and an unsent row that could not be removed.
        const string noRow = "0a1b2c3d-4e5f-6a7b-8c9d-0e1f2a3b4c5d";
        _tickets.Grant(AuthTicketStore.SignupVerified, SecretToken.Hash(noRow)!, Email, SignupService.VerifiedLifetime);
        await service.SetPasswordAsync(SetPassword(noRow));
        var failedDb = ActivityTestDoubles.NewDbName();
        using var other = TestHelpers.CreateDb(failedDb);
        var failing = new RowRemovingMail(failedDb);
        _clock.Advance(OtpChallengeStore.ResendCooldown);
        await new TinOkSignupService(other, failing, _otp, _passes, _tickets, log).RegisterAsync(Request());

        foreach (var expected in new[]
                 {
                     $"sent for signup row {firstRow}", $"exhausted for signup row {firstRow}", "no verified, unclaimed session",
                     "no active signup row for the given token", "OTP verified for signup row", "has no active signup row",
                     "Could not remove unsent signup row",
                 })
            Assert.Contains(expected, log.All);

        foreach (var token in new[] { first, second, noRow })
            for (var i = 0; i + 6 <= token.Length; i++)
                Assert.DoesNotContain(token.Substring(i, 6), log.All);
        // The unsent signup's token never leaves the service, so look for anything shaped like a token or a hash.
        Assert.DoesNotMatch("[A-Za-z0-9_-]{30,}", log.All);
        Assert.DoesNotContain(firstCode, log.All);
        Assert.DoesNotContain(mail.Code, log.All);
    }

    // ── Forgot password ──────────────────────────────────────────────────

    private static async Task<CdnsDbContext> DbWithUser(string name, string? memberEmail)
    {
        var db = TestHelpers.CreateDb(name);
        var member = new Member { FirstName = "Jane", LastName = "Doe", Email = memberEmail };
        db.Members.Add(member);
        await db.SaveChangesAsync();
        db.MemberUsers.Add(new MemberUser
        {
            MemberId = member.MemberId,
            Member = member,
            UserName = Email,
            Password = "x",
            PasswordSalt = "x"
        });
        await db.SaveChangesAsync();
        return db;
    }

    private PasswordResetService Reset(CdnsDbContext db, IMailService mail) =>
        new(db, new Pbkdf2PasswordHasher(), mail, _otp, NullLogger<PasswordResetService>.Instance,
            Cdns.Infrastructure.Tests.Activity.ActivityTestDoubles.RealLogger(db), _clock);

    [Fact]
    public async Task ForgotPassword_SendFails_StillSent_ReleasesPermit()
    {
        using var db = await DbWithUser(nameof(ForgotPassword_SendFails_StillSent_ReleasesPermit), Email);
        var mail = new FakeMailService(result: false);

        var result = await Reset(db, mail).SendOtpAsync(Email);

        // The endpoint ignores the result and always answers 200 { sent = true }.
        Assert.IsType<SendOtpResult.Sent>(result);
        Assert.Single(mail.Sent);
        Assert.True(_otp.TryRecordSend(AuthCacheKeys.ResetSends(Email)).Allowed);
    }

    [Fact]
    public async Task ForgotPassword_SendSucceeds_StartsCooldown()
    {
        using var db = await DbWithUser(nameof(ForgotPassword_SendSucceeds_StartsCooldown), Email);
        var mail = new FakeMailService(result: true);

        Assert.IsType<SendOtpResult.Sent>(await Reset(db, mail).SendOtpAsync(Email));
        Assert.Equal(AuthEmailTemplates.PasswordResetOtpType, Assert.Single(mail.Sent).Type);
        Assert.Equal(OtpCheckResult.Valid, _otp.Check(AuthCacheKeys.ResetOtp(Email), mail.Code, consume: false));
        Assert.False(_otp.TryRecordSend(AuthCacheKeys.ResetSends(Email)).Allowed);
    }

    [Fact]
    public async Task ForgotPassword_NeverSavesTheCode_AndClearsAnOlderOne()
    {
        using var db = await DbWithUser(ActivityTestDoubles.NewDbName(), Email);
        db.MemberUsers.Single().ActivationCode = 999_999; // saved by an earlier version
        await db.SaveChangesAsync();

        await Reset(db, new FakeMailService(result: true)).SendOtpAsync(Email);

        Assert.Equal(0, db.MemberUsers.AsNoTracking().Single().ActivationCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ForgotPasswordAndReset_LeaveTheSignInCodeSettingAlone(bool on)
    {
        using var db = await DbWithUser(ActivityTestDoubles.NewDbName(), Email);
        db.MemberUsers.Single().IsActiveOtp = on;
        await db.SaveChangesAsync();
        var mail = new FakeMailService(result: true);
        var reset = Reset(db, mail);

        await reset.SendOtpAsync(Email);
        Assert.Equal(on, db.MemberUsers.AsNoTracking().Single().IsActiveOtp);

        Assert.IsType<VerifyOtpResult.Valid>(await reset.VerifyOtpAsync(Email, mail.Code));
        Assert.IsType<ResetPasswordResult.Success>(await reset.ResetPasswordAsync(Email, mail.Code, NewPassword));
        Assert.Equal(on, db.MemberUsers.AsNoTracking().Single().IsActiveOtp);
    }

    [Theory] // Member.Email is required in the model, so blank (not null) is the case to cover.
    [InlineData("")]
    [InlineData("  ")]
    public async Task ForgotPassword_BlankMemberEmail_FallsBackToUserName(string? memberEmail)
    {
        using var db = await DbWithUser($"{nameof(ForgotPassword_BlankMemberEmail_FallsBackToUserName)}-{memberEmail?.Length}", memberEmail);
        var mail = new FakeMailService(result: true);

        await Reset(db, mail).SendOtpAsync(Email);

        Assert.Equal([Email], Assert.Single(mail.Sent).To);
    }

    [Fact]
    public async Task ForgotPassword_UnknownUser_SendsNothing()
    {
        using var db = TestHelpers.CreateDb(nameof(ForgotPassword_UnknownUser_SendsNothing));
        var mail = new FakeMailService(result: true);

        Assert.IsType<SendOtpResult.UserNotFound>(await Reset(db, mail).SendOtpAsync("nobody@example.com"));
        Assert.Empty(mail.Sent);
    }
}
