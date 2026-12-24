using Cdns.Application.Auth;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Entities.MemberSignupTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Cdns.Infrastructure.Services.Auth;
using Cdns.Infrastructure.Tests.Activity;
using Cdns.Infrastructure.Tests.AuthLimits;
using Cdns.Infrastructure.Tests.Email;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cdns.Infrastructure.Tests.Auth;

/// <summary>
/// A user name typed with surrounding spaces is the same account, with the same limits. In memory,
/// so these run without PostgreSQL; AuthRegisteredServicesPostgresTests covers the registered services.
/// </summary>
public class TypedUserNameTests
{
    private const string Exact = "typed@x.lk";
    private const string Spaced = "  typed@x.lk\t";
    private const string NewPassword = "NewPass#123";

    private sealed class Kit
    {
        public CdnsDbContext Db { get; } = TestHelpers.CreateDb(ActivityTestDoubles.NewDbName());
        public ManualClock Clock { get; } = new();
        public FakeMailService Mail { get; } = new(result: true);
        public PasswordResetService Reset { get; }

        public Kit()
        {
            var (hash, salt) = new Pbkdf2PasswordHasher().HashNewPassword("Correct#Pass1");
            Db.MemberUsers.Add(new MemberUser
            {
                MemberId = 1, UserName = Exact, Password = hash, PasswordSalt = salt,
                MemberType = MemberType.Member, UserStatusType = UserStatusType.Active,
                Member = new Member { MemberId = 1, Email = Exact, FirstName = "Ty", LastName = "Ped" },
            });
            Db.SaveChanges();
            Reset = new PasswordResetService(Db, new Pbkdf2PasswordHasher(), Mail,
                new OtpChallengeStore(TestCache.Create(), Clock), NullLogger<PasswordResetService>.Instance,
                ActivityTestDoubles.RealLogger(Db, clock: Clock));
        }

        public string Code => Db.MemberUsers.Single().ActivationCode.ToString();
        public string WrongCode => Code == "111111" ? "222222" : "111111";
    }

    [Fact]
    public async Task Login_WithSpaces_UsesTheAccountsAttempts()
    {
        var k = new Kit();
        await using var _ = k.Db;
        var login = LockoutTestKit.Login(k.Db, ActivityTestDoubles.RealLogger(k.Db, clock: k.Clock),
            LockoutTestKit.Store(k.Db, k.Clock), k.Clock);

        for (var i = 0; i < 5; i++)
            Assert.IsType<LoginResult.InvalidCredentials>(await login.LoginAsync(i % 2 == 0 ? Spaced : Exact, "wrong"));

        Assert.IsType<LoginResult.AccountLocked>(await login.LoginAsync(Exact, "Correct#Pass1"));
        Assert.Equal(5, k.Db.MemberActivityLogs.Count(r => r.Activity == "LoginFailed"));
    }

    [Theory]
    [InlineData(Spaced, Exact)]
    [InlineData(Exact, Spaced)]
    [InlineData(Spaced, Spaced)]
    public async Task Reset_WithSpaces_FindsTheAccount_SendsTheCode_AndAcceptsIt(string askedAs, string usedAs)
    {
        var k = new Kit();
        await using var _ = k.Db;

        Assert.IsType<SendOtpResult.Sent>(await k.Reset.SendOtpAsync(askedAs));
        Assert.Equal(Exact, Assert.Single(Assert.Single(k.Mail.Sent).To));

        Assert.IsType<VerifyOtpResult.Valid>(await k.Reset.VerifyOtpAsync(usedAs, k.Code));
        Assert.IsType<ResetPasswordResult.Success>(await k.Reset.ResetPasswordAsync(usedAs, k.Code, NewPassword));
    }

    [Fact]
    public async Task Reset_AddingSpaces_DoesNotSkipTheResendTimer_OrTheHourlyLimit()
    {
        var k = new Kit();
        await using var _ = k.Db;

        for (var i = 0; i < OtpChallengeStore.MaxSendsPerHour; i++)
        {
            var (first, second) = i % 2 == 0 ? (Exact, Spaced) : (Spaced, Exact);
            Assert.IsType<SendOtpResult.Sent>(await k.Reset.SendOtpAsync(first));
            Assert.IsType<SendOtpResult.RateLimited>(await k.Reset.SendOtpAsync(second)); // resend timer
            k.Clock.Advance(OtpChallengeStore.ResendCooldown);
        }

        Assert.IsType<SendOtpResult.RateLimited>(await k.Reset.SendOtpAsync(Exact));
        Assert.IsType<SendOtpResult.RateLimited>(await k.Reset.SendOtpAsync(Spaced));
        Assert.Equal(OtpChallengeStore.MaxSendsPerHour, k.Mail.Sent.Count);
    }

    [Fact]
    public async Task Reset_AddingSpaces_DoesNotGiveMoreTriesAtTheCode()
    {
        var k = new Kit();
        await using var _ = k.Db;
        await k.Reset.SendOtpAsync(Exact);

        // Five wrong tries, spread over both spellings and both endpoints.
        await k.Reset.VerifyOtpAsync(Exact, k.WrongCode);
        await k.Reset.VerifyOtpAsync(Spaced, k.WrongCode);
        await k.Reset.ResetPasswordAsync(Exact, k.WrongCode, NewPassword);
        await k.Reset.ResetPasswordAsync(Spaced, k.WrongCode, NewPassword);
        await k.Reset.VerifyOtpAsync(Spaced, k.WrongCode);

        Assert.IsType<VerifyOtpResult.Invalid>(await k.Reset.VerifyOtpAsync(Exact, k.Code));
        Assert.IsType<ResetPasswordResult.InvalidOtp>(await k.Reset.ResetPasswordAsync(Spaced, k.Code, NewPassword));
    }
}
