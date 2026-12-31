using Cdns.Application.Auth;
using Cdns.Application.Feature.Profile;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Entities.MemberSignupTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Cdns.Infrastructure.Services.Auth;
using Cdns.Infrastructure.Tests.Activity;

namespace Cdns.Infrastructure.Tests.Auth;

/// <summary>
/// The eReg sync creates Masters without a password. A missing password or salt must fail every
/// check, even one the dummy hash would pass, and must still cost a check and an attempt.
/// </summary>
public class NullPasswordTests
{
    private const string Email = "nopass@x.lk";
    private const string Typed = "Typed#Pass1";
    private const long MemberId = 1;

    /// <summary>
    /// Says yes to everything. The dummy hash is random bytes, so no password for it is known; this
    /// stands in for someone typing exactly that password.
    /// </summary>
    private sealed class YesHasher : IPasswordHasher
    {
        public List<(string Hash, string Salt)> Checked { get; } = [];

        public (string Hash, string Salt) HashNewPassword(string plainPassword) => ("new-hash", "new-salt");

        public bool Verify(string plainPassword, string storedHash, string storedSalt)
        {
            Checked.Add((storedHash, storedSalt));
            return true;
        }
    }

    public static TheoryData<string?, string?> Missing => new()
    {
        { null, null },
        { "hash", null },
        { null, "salt" },
    };

    private static CdnsDbContext Db(string? hash, string? salt, bool pendingMaster = false)
    {
        var db = TestHelpers.CreateDb(ActivityTestDoubles.NewDbName());
        db.MemberUsers.Add(new MemberUser
        {
            MemberId = MemberId, UserName = Email, Password = hash, PasswordSalt = salt,
            MemberType = pendingMaster ? MemberType.CompanyMasterMember : MemberType.Member,
            UserStatusType = pendingMaster ? UserStatusType.NotActive : UserStatusType.Active,
            RequiredEregVerification = pendingMaster,
            IsActiveOtp = false,
            Member = new Member { MemberId = MemberId, Email = Email, FirstName = "No", LastName = "Pass" },
        });
        db.SaveChanges();
        return db;
    }

    private static LoginService Login(CdnsDbContext db, IPasswordHasher hasher, bool eregOk = false) =>
        LockoutTestKit.Login(db, ActivityTestDoubles.RealLogger(db), LockoutTestKit.Store(db), eregOk: eregOk, hasher: hasher);

    [Fact]
    public void StoredPassword_StillDecidesNormally()
    {
        var hasher = new Pbkdf2PasswordHasher();
        var (hash, salt) = hasher.HashNewPassword(Typed);

        Assert.True(LoginService.VerifyStored(hasher, Typed, hash, salt));
        Assert.False(LoginService.VerifyStored(hasher, "wrong", hash, salt));
    }

    [Theory]
    [MemberData(nameof(Missing))]
    public async Task Login_Fails_EvenWhenTheDummyMatches(string? hash, string? salt)
    {
        await using var db = Db(hash, salt);
        var hasher = new YesHasher();

        Assert.IsType<LoginResult.InvalidCredentials>(await Login(db, hasher).LoginAsync(Email, Typed));

        // One full check ran, on the dummy values only, and the attempt was counted.
        var (checkedHash, checkedSalt) = Assert.Single(hasher.Checked);
        Assert.Equal(64, Convert.FromBase64String(checkedHash).Length);
        Assert.Equal(34, Convert.FromBase64String(checkedSalt).Length);
        Assert.Equal(1, db.MemberUsers.Single().PasswordAttemptsUsed);
    }

    [Fact]
    public async Task Login_WithTheRealHasher_FailsWithoutThrowing_AndLocksOnTheFifth()
    {
        await using var db = Db(null, null);
        var login = Login(db, new Pbkdf2PasswordHasher());

        for (var i = 0; i < 5; i++)
            Assert.IsType<LoginResult.InvalidCredentials>(await login.LoginAsync(Email, Typed));

        Assert.True(db.MemberUsers.Single().IsWrongAttempt);
        Assert.IsType<LoginResult.AccountLocked>(await login.LoginAsync(Email, Typed));
    }

    [Theory]
    [MemberData(nameof(Missing))]
    public async Task EveryCurrentPasswordCheck_Fails_EvenWhenTheDummyMatches(string? hash, string? salt)
    {
        await using var db = Db(hash, salt);
        var hasher = new YesHasher();
        var profile = LockoutTestKit.Profile(
            db, MemberId, ActivityTestDoubles.RealLogger(db), LockoutTestKit.Store(db), hasher);

        Assert.IsType<ChangePasswordResult.IncorrectCurrentPassword>(await profile.ChangePasswordAsync(Typed, "NewPass#123"));
        Assert.IsType<SendLoginOtpSetupCodeResult.IncorrectCurrentPassword>(await profile.SendLoginOtpSetupCodeAsync(Typed));
        Assert.IsType<DisableLoginOtpResult.IncorrectCurrentPassword>(await profile.DisableLoginOtpAsync(Typed));

        Assert.Equal(3, hasher.Checked.Count);
        var user = db.MemberUsers.Single();
        Assert.Equal(3, user.PasswordAttemptsUsed);
        Assert.Equal(hash, user.Password); // nothing was changed
        Assert.Equal(salt, user.PasswordSalt);
    }

    [Fact]
    public async Task PendingMasterWithoutAPassword_StillReachesEregActivation()
    {
        await using var db = Db(null, null, pendingMaster: true);
        var hasher = new YesHasher();

        Assert.IsType<LoginResult.MasterActivationRequired>(await Login(db, hasher, eregOk: true).LoginAsync(Email, Typed));
        Assert.Empty(hasher.Checked); // eReg decides, not a local password

        Assert.IsType<LoginResult.InvalidCredentials>(await Login(db, hasher, eregOk: false).LoginAsync(Email, Typed));
    }
}
