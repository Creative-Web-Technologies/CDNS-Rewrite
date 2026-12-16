using Cdns.Application.Auth;
using Cdns.Application.Email;
using Cdns.Application.Features.Signup;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Entities.MemberSignupTables;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Cdns.Infrastructure.Services;
using Cdns.Infrastructure.Services.Auth;
using Cdns.Infrastructure.Tests.AuthLimits;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;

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
        CdnsDbContext db, IMailService mail, OtpChallengeStore otp, SignupPassStore passes, AuthTicketStore tickets)
        : SignupService(db, new Pbkdf2PasswordHasher(), new NoIssuer(), mail, otp, passes, tickets,
            NullLogger<SignupService>.Instance)
    {
        protected override Task<int> GetTinStatusAsync(string tin) => Task.FromResult(1);
    }

    private sealed class NoIssuer : IAuthResultIssuer
    {
        public Task<string> IssueAsync(long memberId, string userName, CancellationToken ct = default) =>
            throw new NotSupportedException();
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
        db.TemporaryMembers.Add(new TemporaryMember { Email = Email, GlobalIdentity = "earlier-session", CreatedDateTime = DateTimeOffset.UtcNow });
        db.TemporaryMembers.Add(new TemporaryMember { Email = "other@example.com", GlobalIdentity = "other-session", CreatedDateTime = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync();

        var mail = new FakeMailService(result: false);
        var response = await new TinOkSignupService(db, mail, _otp, _passes, _tickets).RegisterAsync(Request());

        Assert.False(response.Success);
        Assert.Equal("EmailSendFailed", response.Code);
        Assert.Equal(string.Empty, response.TempSignupToken);
        Assert.Single(mail.Sent);

        var rows = await db.TemporaryMembers.AsNoTracking().OrderBy(t => t.GlobalIdentity).ToListAsync();
        Assert.Equal(["earlier-session", "other-session"], rows.Select(r => r.GlobalIdentity));
        Assert.True(rows.Single(r => r.GlobalIdentity == "earlier-session").IsDeleted); // soft-deleted as before
        Assert.False(rows.Single(r => r.GlobalIdentity == "other-session").IsDeleted);  // untouched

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
        var row = await db.TemporaryMembers.SingleAsync(t => t.GlobalIdentity == response.TempSignupToken);
        var message = Assert.Single(mail.Sent);
        Assert.Equal(AuthEmailTemplates.SignupOtpType, message.Type);
        Assert.Equal([Email], message.To);
        Assert.Contains(row.OneTimePassword!.Value.ToString("D6"), message.HtmlBody);
        Assert.False(_otp.TryRecordSend(AuthCacheKeys.SignupSends(Email)).Allowed);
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
        new(db, new Pbkdf2PasswordHasher(), mail, _cache, _otp, NullLogger<PasswordResetService>.Instance,
            Cdns.Infrastructure.Tests.Activity.ActivityTestDoubles.RealLogger(db));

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
        Assert.False(_otp.TryRecordSend(AuthCacheKeys.ResetSends(Email)).Allowed);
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
