using Cdns.Application.Feature.Profile;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Entities.MemberSignupTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Cdns.Infrastructure.Services.Profile;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Cdns.Infrastructure.Tests.Activity;

namespace Cdns.Infrastructure.Tests;

public class ProfileServiceTests
{
    private static readonly Pbkdf2PasswordHasher Hasher = new();

    // 8-byte PNG signature + a little padding — enough for the content sniffer.
    private static readonly byte[] ValidPng =
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x01, 0x02, 0x03];

    private sealed class FakeHostEnvironment : IHostEnvironment
    {
        public string ApplicationName { get; set; } = "Tests";
        public string EnvironmentName { get; set; } = "Development";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static (ProfileService svc, CdnsDbContext db, FileSystemProfileImageStorage storage, HttpContextAccessor http)
        Build(string name, long memberId, Guid? currentSession = null)
    {
        var db = TestHelpers.CreateDb(name);

        var tempFolder = Path.Combine(Path.GetTempPath(), "cdns-tests", Guid.NewGuid().ToString("N"));
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Cdns:Storage:ProfileImagesPath"] = tempFolder })
            .Build();
        var storage = new FileSystemProfileImageStorage(config, new FakeHostEnvironment());

        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        if (currentSession is { } sid)
            http.HttpContext!.Request.Headers.Cookie = $"session_id={sid}";

        var svc = new ProfileService(db, new FakeCurrentUser(memberId), Hasher, storage,
            http, ActivityTestDoubles.RealLogger(db), LockoutTestKit.Store(db), TimeProvider.System);
        return (svc, db, storage, http);
    }

    private static void SeedMemberUser(CdnsDbContext db, long memberId, string password,
        string? email = "acct@x.lk", string? notificationEmail = null, string? profileImage = null)
    {
        var (hash, salt) = Hasher.HashNewPassword(password);
        db.MemberUsers.Add(new MemberUser
        {
            MemberId = memberId,
            UserName = $"user{memberId}@x.lk",
            Password = hash,
            PasswordSalt = salt,
            MemberType = MemberType.Member,
            UserStatusType = UserStatusType.Active,
            Member = new Member
            {
                MemberId = memberId,
                FirstName = "Jane",
                LastName = "Doe",
                Email = email,
                NotificationEmail = notificationEmail,
                ProfileImage = profileImage,
            },
        });
        db.SaveChanges();
    }

    [Fact]
    public async Task ChangePassword_Success_WritesOnePasswordChangedRow()
    {
        var (svc, db, _, _) = Build(nameof(ChangePassword_Success_WritesOnePasswordChangedRow), 1);
        await using var _db = db;
        SeedMemberUser(db, 1, "Current#123");

        var result = await svc.ChangePasswordAsync("Current#123", "NewPass#123");

        Assert.IsType<ChangePasswordResult.Success>(result);
        var row = Assert.Single(db.MemberActivityLogs);
        Assert.Equal(1, row.MemberId);
        Assert.Equal("PasswordChanged", row.Activity);
        Assert.DoesNotContain("NewPass", row.ActivityJson ?? "");
        Assert.DoesNotContain("Current#123", row.ActivityJson ?? "");
    }

    [Fact]
    public async Task ChangePassword_WrongCurrent_WritesOnePasswordChangeFailedRow()
    {
        var (svc, db, _, _) = Build(nameof(ChangePassword_WrongCurrent_WritesOnePasswordChangeFailedRow), 1);
        await using var _db = db;
        SeedMemberUser(db, 1, "Current#123");

        await svc.ChangePasswordAsync("wrong", "NewPass#123");

        // The failure row is what the shared lockout counts; it never holds the password.
        var row = Assert.Single(db.MemberActivityLogs);
        Assert.Equal("PasswordChangeFailed", row.Activity);
        Assert.Contains("WrongCurrentPassword", row.ActivityJson);
        Assert.DoesNotContain("wrong\"", row.ActivityJson);
    }

    [Fact]
    public async Task ChangeNotificationEmail_WritesOneRowWithoutTheAddress()
    {
        var (svc, db, _, _) = Build(nameof(ChangeNotificationEmail_WritesOneRowWithoutTheAddress), 1);
        await using var _db = db;
        SeedMemberUser(db, 1, "Current#123");

        await svc.ChangeNotificationEmailAsync("alerts@x.lk");

        var row = Assert.Single(db.MemberActivityLogs);
        Assert.Equal("NotificationEmailChanged", row.Activity);
        Assert.Equal(1, row.MemberId);
        Assert.DoesNotContain("alerts@x.lk", row.ActivityJson ?? "");
    }

    [Fact]
    public async Task GetProfile_EffectiveEmail_FallsBackThroughChain()
    {
        var (svc, db, _, _) = Build(nameof(GetProfile_EffectiveEmail_FallsBackThroughChain), 1);
        await using var _db = db;
        SeedMemberUser(db, 1, "Current#123", email: "acct@x.lk", notificationEmail: null);

        var dto = await svc.GetProfileAsync();

        Assert.Equal("acct@x.lk", dto.EffectiveNotificationEmail); // notification null → account email
        Assert.Null(dto.NotificationEmail);
        Assert.Equal("Jane Doe", dto.FullName);
        Assert.False(dto.HasProfileImage);
    }

    [Fact]
    public async Task ChangePassword_WrongCurrent_Locks_AfterFiveAttempts()
    {
        var (svc, db, _, _) = Build(nameof(ChangePassword_WrongCurrent_Locks_AfterFiveAttempts), 1);
        await using var _db = db;
        SeedMemberUser(db, 1, "Current#123");

        // Attempts 1–4 report an incorrect password...
        for (var i = 0; i < 4; i++)
            Assert.IsType<ChangePasswordResult.IncorrectCurrentPassword>(
                await svc.ChangePasswordAsync("wrong", "NewPass#123"));

        // ...the 5th trips the lock, reported distinctly...
        Assert.IsType<ChangePasswordResult.AccountLocked>(
            await svc.ChangePasswordAsync("wrong", "NewPass#123"));
        Assert.True(db.MemberUsers.Single().IsWrongAttempt); // counted toward the login lockout

        // ...and while locked, even the CORRECT current password is refused distinctly.
        Assert.IsType<ChangePasswordResult.AccountLocked>(
            await svc.ChangePasswordAsync("Current#123", "NewPass#123"));
    }

    [Fact]
    public async Task ChangePassword_Failures_ShareTheLoginCount_AndWriteTheirOwnEvent()
    {
        var (svc, db, _, _) = Build(nameof(ChangePassword_Failures_ShareTheLoginCount_AndWriteTheirOwnEvent), 1);
        await using var _db = db;
        SeedMemberUser(db, 1, "Current#123");
        var login = LockoutTestKit.Login(db, ActivityTestDoubles.RealLogger(db), LockoutTestKit.Store(db));

        // 2 login failures + 2 change-password failures = 4: not locked yet.
        Assert.IsType<Cdns.Application.Auth.LoginResult.InvalidCredentials>(await login.LoginAsync("user1@x.lk", "wrong"));
        Assert.IsType<Cdns.Application.Auth.LoginResult.InvalidCredentials>(await login.LoginAsync("user1@x.lk", "wrong"));
        Assert.IsType<ChangePasswordResult.IncorrectCurrentPassword>(await svc.ChangePasswordAsync("wrong", "NewPass#123"));
        Assert.IsType<ChangePasswordResult.IncorrectCurrentPassword>(await svc.ChangePasswordAsync("wrong", "NewPass#123"));
        Assert.False(db.MemberUsers.Single().IsWrongAttempt);

        // The 5th, from change-password, locks the account for login too.
        Assert.IsType<ChangePasswordResult.AccountLocked>(await svc.ChangePasswordAsync("wrong", "NewPass#123"));
        Assert.True(db.MemberUsers.Single().IsWrongAttempt);
        Assert.IsType<Cdns.Application.Auth.LoginResult.AccountLocked>(await login.LoginAsync("user1@x.lk", "Current#123"));

        var failed = db.MemberActivityLogs.Where(r => r.Activity == "PasswordChangeFailed").ToList();
        Assert.Equal(3, failed.Count);
        Assert.All(failed, r => Assert.Contains("WrongCurrentPassword", r.ActivityJson));
        Assert.Equal(1, db.MemberActivityLogs.Count(r => r.Activity == "AccountLocked"));
    }

    [Fact]
    public async Task ChangePassword_LosingTheLockRace_ReportsLocked_AndWritesNoLockRow()
    {
        var name = nameof(ChangePassword_LosingTheLockRace_ReportsLocked_AndWritesNoLockRow);
        var db = TestHelpers.CreateDb(name);
        await using var _db = db;
        SeedMemberUser(db, 1, "Current#123");
        var storage = new FileSystemProfileImageStorage(
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Cdns:Storage:ProfileImagesPath"] = Path.Combine(Path.GetTempPath(), "cdns-tests", Guid.NewGuid().ToString("N")),
            }).Build(),
            new FakeHostEnvironment());
        var svc = new ProfileService(db, new FakeCurrentUser(1), Hasher, storage,
            new HttpContextAccessor { HttpContext = new DefaultHttpContext() }, ActivityTestDoubles.RealLogger(db),
            new LosesRaceLockoutStore(LockoutTestKit.Store(db)), TimeProvider.System);

        for (var i = 0; i < 4; i++)
            Assert.IsType<ChangePasswordResult.IncorrectCurrentPassword>(await svc.ChangePasswordAsync("wrong", "NewPass#123"));

        Assert.IsType<ChangePasswordResult.AccountLocked>(await svc.ChangePasswordAsync("wrong", "NewPass#123"));
        Assert.True(db.MemberUsers.Single().IsWrongAttempt);
        Assert.Equal(0, db.MemberActivityLogs.Count(r => r.Activity == "AccountLocked"));
    }

    [Fact]
    public async Task ChangePassword_SameAsCurrent_Rejected()
    {
        var (svc, db, _, _) = Build(nameof(ChangePassword_SameAsCurrent_Rejected), 1);
        await using var _db = db;
        SeedMemberUser(db, 1, "Current#123");

        var r = await svc.ChangePasswordAsync("Current#123", "Current#123");

        Assert.IsType<ChangePasswordResult.SameAsCurrent>(r);
    }

    [Fact]
    public async Task ChangePassword_WeakNew_Rejected()
    {
        var (svc, db, _, _) = Build(nameof(ChangePassword_WeakNew_Rejected), 1);
        await using var _db = db;
        SeedMemberUser(db, 1, "Current#123");

        var r = await svc.ChangePasswordAsync("Current#123", "weak");

        Assert.IsType<ChangePasswordResult.WeakPassword>(r);
    }

    [Fact]
    public async Task ChangePassword_Success_UpdatesHash_AndDeletesOtherSessions_KeepingCurrent()
    {
        var current = Guid.NewGuid();
        var other = Guid.NewGuid();
        var (svc, db, _, _) = Build(nameof(ChangePassword_Success_UpdatesHash_AndDeletesOtherSessions_KeepingCurrent), 1, current);
        await using var _db = db;
        SeedMemberUser(db, 1, "Current#123");
        db.MemberLoginSessions.AddRange(
            new MemberLoginSession { MemberId = 1, UserName = "user1@x.lk", SessionId = current, LoginDateTime = DateTimeOffset.UtcNow },
            new MemberLoginSession { MemberId = 1, UserName = "user1@x.lk", SessionId = other, LoginDateTime = DateTimeOffset.UtcNow });
        db.SaveChanges();

        var r = await svc.ChangePasswordAsync("Current#123", "NewPass#123");

        Assert.IsType<ChangePasswordResult.Success>(r);
        var mu = db.MemberUsers.Single();
        Assert.True(Hasher.Verify("NewPass#123", mu.Password, mu.PasswordSalt));
        var sessions = db.MemberLoginSessions.Select(s => s.SessionId).ToList();
        Assert.Equal(new[] { current }, sessions); // only the current session remains
    }

    [Fact]
    public async Task ChangeNotificationEmail_Validates_Clears_AndStores()
    {
        var (svc, db, _, _) = Build(nameof(ChangeNotificationEmail_Validates_Clears_AndStores), 1);
        await using var _db = db;
        SeedMemberUser(db, 1, "Current#123", email: "acct@x.lk");

        Assert.IsType<ChangeNotificationEmailResult.InvalidEmail>(await svc.ChangeNotificationEmailAsync("not-an-email"));

        var stored = await svc.ChangeNotificationEmailAsync("  notify@x.lk  ");
        var ok = Assert.IsType<ChangeNotificationEmailResult.Success>(stored);
        Assert.Equal("notify@x.lk", ok.NotificationEmail); // trimmed
        Assert.Equal("notify@x.lk", ok.EffectiveNotificationEmail);

        var cleared = await svc.ChangeNotificationEmailAsync("");
        var clearedOk = Assert.IsType<ChangeNotificationEmailResult.Success>(cleared);
        Assert.Null(clearedOk.NotificationEmail);
        Assert.Equal("acct@x.lk", clearedOk.EffectiveNotificationEmail); // falls back to account email
    }

    [Fact]
    public async Task UploadPhoto_RejectsNonImage_AndTooLarge_ThenStoresValid()
    {
        var (svc, db, storage, _) = Build(nameof(UploadPhoto_RejectsNonImage_AndTooLarge_ThenStoresValid), 1);
        await using var _db = db;
        SeedMemberUser(db, 1, "Current#123");

        Assert.IsType<UploadPhotoResult.InvalidImage>(await svc.UploadPhotoAsync([1, 2, 3, 4]));
        Assert.IsType<UploadPhotoResult.ImageTooLarge>(await svc.UploadPhotoAsync(new byte[2 * 1024 * 1024 + 1]));

        Assert.IsType<UploadPhotoResult.Success>(await svc.UploadPhotoAsync(ValidPng));

        var stored = db.Members.Single().ProfileImage;
        Assert.True(storage.IsManaged(1, stored));
        var photo = await svc.GetPhotoAsync();
        Assert.NotNull(photo);
        Assert.Equal("image/png", photo!.ContentType);
    }

    [Fact]
    public async Task GetPhoto_LegacyAbsoluteUrl_TreatedAsNoImage()
    {
        var (svc, db, _, _) = Build(nameof(GetPhoto_LegacyAbsoluteUrl_TreatedAsNoImage), 1);
        await using var _db = db;
        SeedMemberUser(db, 1, "Current#123", profileImage: "https://old.example/uploads/member/1.png");

        Assert.Null(await svc.GetPhotoAsync()); // legacy URL → 404 / no image
        Assert.False((await svc.GetProfileAsync()).HasProfileImage);
    }

    [Fact]
    public void Storage_IsManaged_IsScopedToMember()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Cdns:Storage:ProfileImagesPath"] = Path.GetTempPath() })
            .Build();
        var storage = new FileSystemProfileImageStorage(config, new FakeHostEnvironment());

        var name = $"2_{Guid.NewGuid():N}.png";
        Assert.True(storage.IsManaged(2, name));
        Assert.False(storage.IsManaged(1, name)); // another member's file is not managed for member 1
    }
}
