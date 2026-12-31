using Cdns.Application.Email;
using Cdns.Application.Feature.Profile;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Entities.MemberSignupTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Cdns.Infrastructure.Services.Auth;
using Cdns.Infrastructure.Services.Profile;
using Cdns.Infrastructure.Tests.Activity;
using Cdns.Infrastructure.Tests.AuthLimits;
using Cdns.Infrastructure.Tests.Email;

namespace Cdns.Infrastructure.Tests.Auth;

/// <summary>Turning the sign-in code on (password, then an emailed code) and off (password only).</summary>
public class LoginOtpSettingsTests
{
    private const string Email = "settings@x.lk";
    private const string Password = "Correct#Pass1";
    private const long MemberId = 1;

    private sealed class Kit : IDisposable
    {
        public ManualClock Clock { get; } = new();
        public FakeMailService Mail { get; }
        public CdnsDbContext Db { get; }
        public OtpChallengeStore Otp { get; }
        public ProfileService Settings { get; }

        public Kit(bool on = false, bool mailWorks = true)
        {
            Db = TestHelpers.CreateDb(ActivityTestDoubles.NewDbName());
            var (hash, salt) = new Pbkdf2PasswordHasher().HashNewPassword(Password);
            Db.MemberUsers.Add(new MemberUser
            {
                MemberId = MemberId, UserName = "login@x.lk", Password = hash, PasswordSalt = salt, IsActiveOtp = on,
                MemberType = MemberType.Member, UserStatusType = UserStatusType.Active,
                Member = new Member
                {
                    MemberId = MemberId, Email = Email, NotificationEmail = "alerts@x.lk", FirstName = "Set", LastName = "Tings",
                },
            });
            Db.SaveChanges();

            Mail = new FakeMailService(mailWorks);
            Otp = new OtpChallengeStore(TestCache.Create(), Clock);
            Settings = LockoutTestKit.Profile(Db, MemberId, ActivityTestDoubles.RealLogger(Db, clock: Clock),
                LockoutTestKit.Store(Db, Clock), otp: Otp, mail: Mail);
        }

        public MemberUser User => Db.MemberUsers.Single();
        public string[] History => Db.MemberActivityLogs.OrderBy(r => r.MemberActivityLogId).Select(r => r.Activity!).ToArray();
        public void Dispose() => Db.Dispose();
    }

    private static string Wrong(string code) => code == "111111" ? "222222" : "111111";

    [Fact]
    public async Task TurnOn_NeedsThePasswordAndTheCode_AndChangesOnlyAfterTheCode()
    {
        using var k = new Kit();

        Assert.Equal(new SendLoginOtpSetupCodeResult.Sent(false, 60), await k.Settings.SendLoginOtpSetupCodeAsync(Password));
        var email = Assert.Single(k.Mail.Sent);
        Assert.Equal([Email], email.To); // the account email, where sign-in codes will go
        Assert.Equal(AuthEmailTemplates.LoginOtpSetupType, email.Type);
        Assert.False(k.User.IsActiveOtp);
        Assert.Equal(0, k.User.PasswordAttemptsUsed);

        Assert.IsType<EnableLoginOtpResult.InvalidCode>(await k.Settings.EnableLoginOtpAsync(Wrong(k.Mail.Code)));
        Assert.False(k.User.IsActiveOtp);

        Assert.IsType<EnableLoginOtpResult.Success>(await k.Settings.EnableLoginOtpAsync(k.Mail.Code));
        Assert.True(k.User.IsActiveOtp);
        Assert.Equal(["LoginOtpChangeFailed", "LoginOtpEnabled"], k.History);
        Assert.IsType<EnableLoginOtpResult.CodeExpired>(await k.Settings.EnableLoginOtpAsync(k.Mail.Code)); // single use
    }

    [Fact]
    public async Task TurnOn_WithoutAskingForACode_IsRefused()
    {
        using var k = new Kit();
        Assert.IsType<EnableLoginOtpResult.CodeExpired>(await k.Settings.EnableLoginOtpAsync("123456"));
        Assert.False(k.User.IsActiveOtp);
    }

    [Fact]
    public async Task TurnOn_CodeRules_TenMinutesAndFiveTries()
    {
        using var k = new Kit();
        await k.Settings.SendLoginOtpSetupCodeAsync(Password);
        k.Clock.Advance(TimeSpan.FromMinutes(10));
        Assert.IsType<EnableLoginOtpResult.CodeExpired>(await k.Settings.EnableLoginOtpAsync(k.Mail.Code));

        await k.Settings.SendLoginOtpSetupCodeAsync(Password);
        for (var i = 0; i < 5; i++)
            Assert.IsType<EnableLoginOtpResult.InvalidCode>(await k.Settings.EnableLoginOtpAsync(Wrong(k.Mail.Code)));
        Assert.IsType<EnableLoginOtpResult.CodeExpired>(await k.Settings.EnableLoginOtpAsync(k.Mail.Code));

        Assert.False(k.User.IsActiveOtp);
        Assert.False(k.User.IsWrongAttempt); // the member is signed in; a mistyped code does not lock the account
    }

    [Fact]
    public async Task TurnOn_SignInAndResetCodes_DoNotCount()
    {
        using var k = new Kit();
        await k.Settings.SendLoginOtpSetupCodeAsync(Password);
        foreach (var other in new[] { AuthCacheKeys.LoginOtp(MemberId), AuthCacheKeys.ResetOtp("login@x.lk") })
        {
            var code = k.Otp.Issue(other).ToString();
            if (code != k.Mail.Code)
                Assert.IsType<EnableLoginOtpResult.InvalidCode>(await k.Settings.EnableLoginOtpAsync(code));
        }
        Assert.False(k.User.IsActiveOtp);
    }

    [Fact]
    public async Task TurnOn_AskingAgain_ReusesTheLiveCode_ThenTheHourlyLimitApplies()
    {
        using var k = new Kit();
        await k.Settings.SendLoginOtpSetupCodeAsync(Password);
        k.Clock.Advance(TimeSpan.FromSeconds(15));
        Assert.Equal(new SendLoginOtpSetupCodeResult.Sent(true, 45), await k.Settings.SendLoginOtpSetupCodeAsync(Password));
        Assert.Single(k.Mail.Sent);

        for (var i = 0; i < 4; i++)
        {
            k.Clock.Advance(TimeSpan.FromSeconds(60));
            await k.Settings.SendLoginOtpSetupCodeAsync(Password);
        }
        Assert.Equal(5, k.Mail.Sent.Count);
        k.Clock.Advance(TimeSpan.FromMinutes(10)); // the last code is gone; 855 seconds since the first send
        Assert.Equal(new SendLoginOtpSetupCodeResult.TooSoon(3600 - 855), await k.Settings.SendLoginOtpSetupCodeAsync(Password));
    }

    [Fact]
    public async Task TurnOn_EmailFails_ChangesNothing()
    {
        using var k = new Kit(mailWorks: false);
        Assert.IsType<SendLoginOtpSetupCodeResult.EmailNotSent>(await k.Settings.SendLoginOtpSetupCodeAsync(Password));
        Assert.IsType<EnableLoginOtpResult.CodeExpired>(await k.Settings.EnableLoginOtpAsync(k.Mail.Code));
        Assert.False(k.User.IsActiveOtp);
    }

    [Fact]
    public async Task TurnOn_WhenAlreadyOn_SendsNothing()
    {
        using var k = new Kit(on: true);
        Assert.IsType<SendLoginOtpSetupCodeResult.AlreadyOn>(await k.Settings.SendLoginOtpSetupCodeAsync(Password));
        Assert.Empty(k.Mail.Sent);
    }

    [Fact]
    public async Task TurnOff_NeedsOnlyThePassword_AndIsRecordedOnce()
    {
        using var k = new Kit(on: true);

        Assert.IsType<DisableLoginOtpResult.IncorrectCurrentPassword>(await k.Settings.DisableLoginOtpAsync("wrong"));
        Assert.True(k.User.IsActiveOtp);
        Assert.Equal(1, k.User.PasswordAttemptsUsed);

        Assert.IsType<DisableLoginOtpResult.Success>(await k.Settings.DisableLoginOtpAsync(Password));
        Assert.IsType<DisableLoginOtpResult.Success>(await k.Settings.DisableLoginOtpAsync(Password));
        Assert.False(k.User.IsActiveOtp);
        Assert.Equal(1, k.User.PasswordAttemptsUsed); // the earlier failure still counts
        Assert.Empty(k.Mail.Sent);
        Assert.Equal(["LoginOtpChangeFailed", "LoginOtpDisabled"], k.History);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WrongPasswords_ShareTheLoginLockout(bool on)
    {
        using var k = new Kit(on);
        async Task<object> Try(string password) => on
            ? await k.Settings.DisableLoginOtpAsync(password)
            : await k.Settings.SendLoginOtpSetupCodeAsync(password);

        for (var i = 0; i < 4; i++) Assert.Equal("IncorrectCurrentPassword", (await Try("wrong")).GetType().Name);
        Assert.Equal("AccountLocked", (await Try("wrong")).GetType().Name);
        Assert.Equal("AccountLocked", (await Try(Password)).GetType().Name);

        Assert.True(k.User.IsWrongAttempt);
        Assert.Equal(on, k.User.IsActiveOtp);
        Assert.Empty(k.Mail.Sent);
        Assert.Equal(1, k.History.Count(a => a == "AccountLocked"));
    }
}
