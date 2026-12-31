using System.Text;
using Cdns.Api.Endpoints.Auth;
using Cdns.Application.Auth;
using Cdns.Application.Email;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Entities.MemberSignupTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Cdns.Infrastructure.Services.Auth;
using Cdns.Infrastructure.Tests.Activity;
using Cdns.Infrastructure.Tests.AuthLimits;
using Cdns.Infrastructure.Tests.Email;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cdns.Infrastructure.Tests.Auth;

/// <summary>
/// The emailed sign-in code, over an InMemory database and a hand-moved clock. What depends on the
/// real SQL (parallel requests, the session row and cookie) is in LoginOtpPostgresTests.
/// </summary>
public class LoginOtpTests
{
    private const string Email = "code@x.lk";
    private const string Password = "Correct#Pass1";
    private const long MemberId = 1;

    /// <summary>A mail server that can be switched off and on.</summary>
    private sealed class SwitchableMail : IMailService
    {
        public bool Works { get; set; } = true;
        public MailSendResult? Result { get; set; }
        public List<EmailMessage> Sent { get; } = new();
        public string Code => EmailCode.In(Sent[^1].TextBody!);

        public Task<MailSendResult> SendEmailAsync(EmailMessage message, CancellationToken ct = default)
        {
            if (Works) Sent.Add(message);
            return Task.FromResult(Result ?? (Works
                ? MailSendResult.Delivered()
                : MailSendResult.Failure("TestFailure")));
        }
    }

    private sealed class CountingIssuer : IAuthResultIssuer
    {
        public int Sessions { get; private set; }

        public Task<string> IssueAsync(long memberId, string userName, CancellationToken ct = default)
        {
            Sessions++;
            return Task.FromResult(Guid.NewGuid().ToString());
        }
    }

    private sealed class Kit : IDisposable
    {
        public ManualClock Clock { get; } = new();
        public SwitchableMail Mail { get; } = new();
        public CountingIssuer Issuer { get; } = new();
        public CdnsDbContext Db { get; }
        public OtpChallengeStore Otp { get; }
        public LoginOtpService Codes { get; }
        public LoginService Login { get; }

        public Kit(bool on = true, MemberType type = MemberType.Member, bool requiredEreg = false, string memberEmail = Email,
            string? notificationEmail = null)
        {
            Db = TestHelpers.CreateDb(ActivityTestDoubles.NewDbName());
            var (hash, salt) = new Pbkdf2PasswordHasher().HashNewPassword(Password);
            Db.MemberUsers.Add(new MemberUser
            {
                MemberId = MemberId, UserName = Email, Password = hash, PasswordSalt = salt, IsActiveOtp = on,
                MemberType = type, UserStatusType = UserStatusType.Active, RequiredEregVerification = requiredEreg,
                Member = new Member
                {
                    MemberId = MemberId, Email = memberEmail, NotificationEmail = notificationEmail, FirstName = "Co", LastName = "De",
                },
            });
            Db.SaveChanges();

            var cache = TestCache.Create();
            var logger = ActivityTestDoubles.RealLogger(Db, clock: Clock);
            var store = LockoutTestKit.Store(Db, Clock);
            Otp = new OtpChallengeStore(cache, Clock);
            Codes = new LoginOtpService(Db, Otp, new EmailedCodeSender(Otp, Mail), new AuthTicketStore(cache, Clock),
                store, Issuer, logger, Clock);
            Login = LockoutTestKit.Login(Db, logger, store, Clock, eregOk: true, loginOtp: Codes);
        }

        public MemberUser User => Db.MemberUsers.Single();
        public int Rows(string activity) => Db.MemberActivityLogs.Count(r => r.Activity == activity);
        public Task<LoginResult> SignInAsync(string password = Password) => Login.LoginAsync(Email, password);

        public async Task<LoginResult.OtpRequired> CodeStepAsync() =>
            Assert.IsType<LoginResult.OtpRequired>(await SignInAsync());

        public void Wait(int seconds) => Clock.Advance(TimeSpan.FromSeconds(seconds));
        public void Dispose() => Db.Dispose();
    }

    private static string Wrong(string code) => code == "111111" ? "222222" : "111111";

    // ── The two steps ─────────────────────────────────────────────────────────

    [Fact]
    public async Task Off_SignsInWithThePasswordAlone_AsBefore()
    {
        using var k = new Kit(on: false);

        Assert.IsType<LoginResult.Success>(await k.SignInAsync());

        Assert.Empty(k.Mail.Sent);
        Assert.Equal(1, k.Rows("LoginSucceeded"));
    }

    [Theory]
    [InlineData(MemberType.Member, "Member")]
    [InlineData(MemberType.CompanyMasterMember, "Company")]
    public async Task On_NoSessionUntilTheCodeIsRight(MemberType type, string portal)
    {
        using var k = new Kit(type: type);

        var step = await k.CodeStepAsync();
        Assert.False(step.SentRecently);
        Assert.Equal(60, step.ResendAfterSeconds);
        Assert.Equal("c***@x.lk", step.MaskedEmail);
        Assert.Equal(AuthEmailTemplates.LoginOtpType, Assert.Single(k.Mail.Sent).Type);
        Assert.Equal(0, k.Issuer.Sessions);
        Assert.Equal(0, k.Rows("LoginSucceeded"));

        var done = Assert.IsType<LoginOtpResult.Success>(await k.Codes.VerifyAsync(step.Ticket, k.Mail.Code));
        Assert.Equal(portal, done.Portal);
        Assert.Equal(1, k.Issuer.Sessions);
        Assert.Equal(1, k.Rows("LoginSucceeded"));
        Assert.Null(k.User.PasswordAttemptWindowStart);
    }

    [Fact]
    public async Task CodeGoesToTheAccountEmail_NotTheNotificationEmail()
    {
        using var k = new Kit(memberEmail: "account@x.lk", notificationEmail: "alerts@x.lk");
        await k.CodeStepAsync();
        Assert.Equal(["account@x.lk"], Assert.Single(k.Mail.Sent).To);
    }

    [Fact]
    public async Task TicketAndCode_WorkOnce()
    {
        using var k = new Kit();
        var step = await k.CodeStepAsync();
        await k.Codes.VerifyAsync(step.Ticket, k.Mail.Code);

        Assert.IsType<LoginOtpResult.InvalidTicket>(await k.Codes.VerifyAsync(step.Ticket, k.Mail.Code));
        Assert.IsType<ResendLoginOtpResult.InvalidTicket>(await k.Codes.ResendAsync(step.Ticket));
        Assert.Equal(1, k.Issuer.Sessions);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-ticket")]
    public async Task UnknownTicket_IsRefused(string? ticket)
    {
        using var k = new Kit();
        await k.CodeStepAsync();
        Assert.IsType<LoginOtpResult.InvalidTicket>(await k.Codes.VerifyAsync(ticket, k.Mail.Code));
        Assert.IsType<ResendLoginOtpResult.InvalidTicket>(await k.Codes.ResendAsync(ticket));
        Assert.Equal(0, k.Issuer.Sessions);
    }

    [Fact]
    public async Task ExpiredCode_IsRefused_WithoutUsingAnAttempt_AndANewOneWorks()
    {
        using var k = new Kit();
        var step = await k.CodeStepAsync();
        k.Wait(10 * 60);

        Assert.IsType<LoginOtpResult.CodeExpired>(await k.Codes.VerifyAsync(step.Ticket, k.Mail.Code));
        Assert.Equal(0, k.User.PasswordAttemptsUsed);

        Assert.IsType<ResendLoginOtpResult.Sent>(await k.Codes.ResendAsync(step.Ticket));
        Assert.IsType<LoginOtpResult.Success>(await k.Codes.VerifyAsync(step.Ticket, k.Mail.Code));
    }

    [Fact]
    public async Task Ticket_EndsTwentyMinutesAfterThePassword_EvenAfterAResend()
    {
        using var k = new Kit();
        var step = await k.CodeStepAsync();
        k.Wait(15 * 60);
        Assert.IsType<ResendLoginOtpResult.Sent>(await k.Codes.ResendAsync(step.Ticket));
        k.Wait(5 * 60);

        Assert.IsType<LoginOtpResult.InvalidTicket>(await k.Codes.VerifyAsync(step.Ticket, k.Mail.Code));
        Assert.Equal(0, k.Issuer.Sessions);
    }

    [Fact]
    public async Task ResetAndSettingsCodes_DoNotSignIn_AndASignInCodeDoesNotReset()
    {
        using var k = new Kit();
        var step = await k.CodeStepAsync();
        var reset = k.Otp.Issue(AuthCacheKeys.ResetOtp(Email)).ToString();
        var setup = k.Otp.Issue(AuthCacheKeys.LoginOtpSetup(MemberId)).ToString();

        if (reset != k.Mail.Code)
            Assert.IsType<LoginOtpResult.InvalidCode>(await k.Codes.VerifyAsync(step.Ticket, reset));
        if (setup != k.Mail.Code)
            Assert.IsType<LoginOtpResult.InvalidCode>(await k.Codes.VerifyAsync(step.Ticket, setup));
        if (reset != k.Mail.Code)
            Assert.Equal(OtpCheckResult.Invalid, k.Otp.Check(AuthCacheKeys.ResetOtp(Email), k.Mail.Code, consume: true));
        Assert.Equal(0, k.Issuer.Sessions);
    }

    [Theory]
    [InlineData(UserStatusType.Suspended)]
    [InlineData(UserStatusType.Deactivated)]
    [InlineData(UserStatusType.NotActive)]
    public async Task AccountBlockedBetweenTheSteps_GetsNoSessionAndNoNewCode(UserStatusType status)
    {
        using var k = new Kit();
        var first = await k.CodeStepAsync();
        var second = await k.CodeStepAsync();
        k.User.UserStatusType = status;
        await k.Db.SaveChangesAsync();
        k.Wait(61);

        Assert.IsType<LoginOtpResult.InvalidTicket>(await k.Codes.VerifyAsync(first.Ticket, k.Mail.Code));
        Assert.IsType<ResendLoginOtpResult.InvalidTicket>(await k.Codes.ResendAsync(second.Ticket));
        Assert.Equal(0, k.Issuer.Sessions);
        Assert.Single(k.Mail.Sent);
    }

    [Fact]
    public async Task AccountLockedBetweenTheSteps_GetsNoSessionAndNoNewCode()
    {
        using var k = new Kit();
        var first = await k.CodeStepAsync();
        var second = await k.CodeStepAsync();
        for (var i = 0; i < 5; i++) await k.SignInAsync("wrong");
        Assert.True(k.User.IsWrongAttempt);
        k.Wait(61);

        Assert.IsType<LoginOtpResult.AccountLocked>(await k.Codes.VerifyAsync(first.Ticket, k.Mail.Code));
        Assert.IsType<ResendLoginOtpResult.AccountLocked>(await k.Codes.ResendAsync(second.Ticket));
        Assert.Equal(0, k.Issuer.Sessions);
        Assert.Single(k.Mail.Sent);
    }

    [Fact]
    public async Task MasterFirstLogin_GoesToActivation_WithoutACode()
    {
        using var k = new Kit(type: MemberType.CompanyMasterMember, requiredEreg: true);
        Assert.IsType<LoginResult.MasterActivationRequired>(await k.SignInAsync());
        Assert.Empty(k.Mail.Sent);
    }

    // ── Email failure ─────────────────────────────────────────────────────────

    [Fact]
    public async Task EmailFails_ClearError_NoTicketOrSession_AndARetryWorksAtOnce()
    {
        using var k = new Kit();
        k.Mail.Works = false;
        for (var i = 0; i < 6; i++) // failed sends never use up the hourly limit
            Assert.IsType<LoginResult.OtpNotSent>(await k.SignInAsync());
        Assert.False(k.Otp.HasLiveCode(AuthCacheKeys.LoginOtp(MemberId)));
        Assert.Equal(0, k.Issuer.Sessions);

        k.Mail.Works = true;
        var step = await k.CodeStepAsync();
        k.Wait(61);
        k.Mail.Works = false;
        Assert.IsType<ResendLoginOtpResult.EmailNotSent>(await k.Codes.ResendAsync(step.Ticket));
        k.Mail.Works = true;
        Assert.IsType<ResendLoginOtpResult.Sent>(await k.Codes.ResendAsync(step.Ticket));
        Assert.IsType<LoginOtpResult.Success>(await k.Codes.VerifyAsync(step.Ticket, k.Mail.Code));
    }

    [Fact]
    public async Task SkippedEmail_WithDevelopmentCodeLogging_StillAllowsCodeChallenge()
    {
        using var k = new Kit();
        k.Mail.Result = MailSendResult.Skipped();

        await k.CodeStepAsync();

        Assert.True(k.Otp.HasLiveCode(AuthCacheKeys.LoginOtp(MemberId)));
    }

    // ── A: the attempt counter ────────────────────────────────────────────────

    [Fact]
    public async Task A_ManyCorrectPasswordsWithoutTheCode_NeverLock()
    {
        using var k = new Kit();
        for (var i = 0; i < 12; i++)
        {
            await k.CodeStepAsync();
            Assert.Equal(0, k.User.PasswordAttemptsUsed);
        }
        Assert.False(k.User.IsWrongAttempt);
        Assert.Equal(0, k.Rows("AccountLocked"));
    }

    [Fact]
    public async Task A_CorrectPassword_KeepsEarlierFailures_AndOnlyTheCodeClearsThem()
    {
        using var k = new Kit();
        for (var i = 0; i < 3; i++) await k.SignInAsync("wrong");

        var step = await k.CodeStepAsync();
        await k.CodeStepAsync();
        Assert.Equal(3, k.User.PasswordAttemptsUsed);

        Assert.IsType<LoginOtpResult.Success>(await k.Codes.VerifyAsync(step.Ticket, k.Mail.Code));
        Assert.Equal(0, k.User.PasswordAttemptsUsed);
    }

    [Fact]
    public async Task A_WrongPasswordsAndWrongCodes_ShareTheFiveAttempts()
    {
        using var k = new Kit();
        for (var i = 0; i < 4; i++) await k.SignInAsync("wrong");
        var step = await k.CodeStepAsync(); // the fifth attempt, given back
        Assert.False(k.User.IsWrongAttempt);

        Assert.IsType<LoginOtpResult.AccountLocked>(await k.Codes.VerifyAsync(step.Ticket, Wrong(k.Mail.Code)));
        Assert.True(k.User.IsWrongAttempt);
    }

    [Theory]
    [InlineData(false)] // inside the wait: the same code each time
    [InlineData(true)] // after the wait: a new code each time
    public async Task A_SigningInAgain_GivesNoMoreTriesAtTheCode(bool newCodeEachTime)
    {
        using var k = new Kit();
        for (var i = 1; i <= 5; i++)
        {
            var step = await k.CodeStepAsync();
            var result = await k.Codes.VerifyAsync(step.Ticket, Wrong(k.Mail.Code));
            if (i < 5) Assert.IsType<LoginOtpResult.InvalidCode>(result);
            else Assert.IsType<LoginOtpResult.AccountLocked>(result);
            if (newCodeEachTime) k.Wait(61);
        }

        Assert.Equal(newCodeEachTime ? 5 : 1, k.Mail.Sent.Count);
        Assert.True(k.User.IsWrongAttempt);
        Assert.Equal(5, k.Db.MemberActivityLogs.Count(r => r.Activity == "LoginFailed" && r.ActivityJson!.Contains("WrongOtp")));
        Assert.Equal(1, k.Rows("AccountLocked"));
        Assert.IsType<LoginResult.AccountLocked>(await k.SignInAsync());
        Assert.Equal(0, k.Issuer.Sessions);
    }

    [Fact]
    public async Task WrongCode_LeavesTheTicketUsable_AndMalformedOnesUseNoAttempt()
    {
        using var k = new Kit();
        var step = await k.CodeStepAsync();
        foreach (var malformed in new[] { null, "", "12345", "1234567", "abcdef" })
            Assert.IsType<LoginOtpResult.InvalidCode>(await k.Codes.VerifyAsync(step.Ticket, malformed));
        Assert.Equal(0, k.User.PasswordAttemptsUsed);

        Assert.IsType<LoginOtpResult.InvalidCode>(await k.Codes.VerifyAsync(step.Ticket, Wrong(k.Mail.Code)));
        Assert.Equal(1, k.User.PasswordAttemptsUsed);
        Assert.IsType<LoginOtpResult.Success>(await k.Codes.VerifyAsync(step.Ticket, k.Mail.Code));
    }

    // ── B: signing in again inside the 60-second wait ─────────────────────────

    [Fact]
    public async Task B_SignInAgainInsideTheWait_NewTicketSameCode_NoSecondEmail()
    {
        using var k = new Kit();
        var first = await k.CodeStepAsync();
        k.Wait(18);

        var second = await k.CodeStepAsync();
        Assert.NotEqual(first.Ticket, second.Ticket);
        Assert.True(second.SentRecently);
        Assert.Equal(42, second.ResendAfterSeconds);
        Assert.Single(k.Mail.Sent);

        Assert.IsType<LoginOtpResult.Success>(await k.Codes.VerifyAsync(second.Ticket, k.Mail.Code));
        // The code is used up for the older sign-in too.
        Assert.IsType<LoginOtpResult.CodeExpired>(await k.Codes.VerifyAsync(first.Ticket, k.Mail.Code));
        Assert.Equal(1, k.Issuer.Sessions);
    }

    [Fact]
    public async Task B_ReusingTheCode_DoesNotResetItsTriesOrItsExpiry()
    {
        using var k = new Kit();
        var key = AuthCacheKeys.LoginOtp(MemberId);
        await k.CodeStepAsync();
        // Straight at the store, so only the code's own 5 tries are counted here.
        for (var i = 0; i < 4; i++) k.Otp.Check(key, Wrong(k.Mail.Code), consume: true);

        Assert.True((await k.CodeStepAsync()).SentRecently);
        k.Otp.Check(key, Wrong(k.Mail.Code), consume: true);
        Assert.Equal(OtpCheckResult.Invalid, k.Otp.Check(key, k.Mail.Code, consume: true)); // the sixth try
    }

    [Fact]
    public async Task B_InsideTheWait_WithoutALiveCode_SaysWhenToTryAgain()
    {
        using var k = new Kit();
        var step = await k.CodeStepAsync();
        await k.Codes.VerifyAsync(step.Ticket, k.Mail.Code); // signed in, then out again
        k.Wait(20);

        Assert.Equal(new LoginResult.OtpWait(40), await k.SignInAsync());
        k.Wait(40);
        Assert.False((await k.CodeStepAsync()).SentRecently);
    }

    [Fact]
    public async Task Resend_KeepsTheWait_AndTheOldCodeStopsWorkingAfterIt()
    {
        using var k = new Kit();
        var step = await k.CodeStepAsync();
        var old = k.Mail.Code;
        Assert.Equal(new ResendLoginOtpResult.TooSoon(60), await k.Codes.ResendAsync(step.Ticket));

        k.Wait(60);
        Assert.IsType<ResendLoginOtpResult.Sent>(await k.Codes.ResendAsync(step.Ticket));
        if (old != k.Mail.Code)
            Assert.IsType<LoginOtpResult.InvalidCode>(await k.Codes.VerifyAsync(step.Ticket, old));
        Assert.IsType<LoginOtpResult.Success>(await k.Codes.VerifyAsync(step.Ticket, k.Mail.Code));
    }

    // ── C: the hourly send limit ──────────────────────────────────────────────

    [Fact]
    public async Task C_HourlyLimit_ALiveCodeStillWorks_ThenTheWaitIsShown()
    {
        using var k = new Kit();
        for (var i = 0; i < 5; i++)
        {
            Assert.False((await k.CodeStepAsync()).SentRecently);
            k.Wait(61);
        }

        // 5 sends used, 305 seconds after the first one; the last code is still live.
        var step = await k.CodeStepAsync();
        Assert.True(step.SentRecently);
        Assert.Equal(3600 - 305, step.ResendAfterSeconds);
        Assert.Equal(5, k.Mail.Sent.Count);
        Assert.Equal(new ResendLoginOtpResult.TooSoon(3600 - 305), await k.Codes.ResendAsync(step.Ticket));
        Assert.IsType<LoginOtpResult.Success>(await k.Codes.VerifyAsync(step.Ticket, k.Mail.Code));

        // No live code any more: told when, and it works then.
        Assert.Equal(new LoginResult.OtpWait(3600 - 305), await k.SignInAsync());
        k.Wait(3600 - 305);
        await k.CodeStepAsync();
        Assert.Equal(6, k.Mail.Sent.Count);
    }

    // ── What the page receives ────────────────────────────────────────────────

    private sealed class StubLogin(LoginResult answer) : ILoginService
    {
        public Task<LoginResult> LoginAsync(string userName, string password, CancellationToken ct = default) =>
            Task.FromResult(answer);
    }

    private static async Task<(int Status, string Body)> RunAsync(IResult result)
    {
        var body = new MemoryStream();
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider(),
            Response = { Body = body },
        };
        await result.ExecuteAsync(context);
        Assert.False(context.Response.Headers.ContainsKey("Set-Cookie"));
        return (context.Response.StatusCode, Encoding.UTF8.GetString(body.ToArray()));
    }

    private static async Task<(int, string)> PostLoginAsync(LoginResult answer) =>
        await RunAsync(await AuthEndpoints.LoginAsync(new LoginRequest("u", "p"), new StubLogin(answer), default));

    [Fact]
    public async Task LoginEndpoint_Answers()
    {
        Assert.Equal((200, """{"type":"otpRequired","ticket":"t","maskedEmail":"c***@x.lk","sentRecently":true,"resendAfterSeconds":42}"""),
            await PostLoginAsync(new LoginResult.OtpRequired("t", "c***@x.lk", true, 42)));
        Assert.Equal((503, """{"code":"EmailSendFailed"}"""), await PostLoginAsync(new LoginResult.OtpNotSent()));
        Assert.Equal((429, """{"code":"TooManyRequests","retryAfterSeconds":40}"""),
            await PostLoginAsync(new LoginResult.OtpWait(40)));
    }

    [Fact]
    public async Task CodeEndpoints_Answer()
    {
        using var k = new Kit();
        var step = await k.CodeStepAsync();
        Task<IResult> Verify(string? ticket, string? code) =>
            AuthEndpoints.VerifyLoginOtpAsync(new VerifyLoginOtpHttpRequest(ticket, code), k.Codes, default);

        Assert.Equal((400, """{"code":"InvalidLoginTicket"}"""), await RunAsync(await Verify("other", k.Mail.Code)));
        Assert.Equal((400, """{"code":"InvalidOtp"}"""), await RunAsync(await Verify(step.Ticket, Wrong(k.Mail.Code))));
        Assert.Equal((429, """{"code":"TooManyRequests","retryAfterSeconds":60}"""),
            await RunAsync(await AuthEndpoints.ResendLoginOtpAsync(new ResendLoginOtpHttpRequest(step.Ticket), k.Codes, default)));
        Assert.Equal((200, """{"type":"success","portal":"Member"}"""), await RunAsync(await Verify(step.Ticket, k.Mail.Code)));
    }
}
