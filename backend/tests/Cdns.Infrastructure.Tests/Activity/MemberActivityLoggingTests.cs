using System.Net;
using System.Text.Json;
using Cdns.Api.Endpoints.Auth;
using Cdns.Application.Auth;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Entities.MemberSignupTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Cdns.Infrastructure.Services.Activity;
using Cdns.Infrastructure.Services.Auth;
using Cdns.Infrastructure.Tests.AuthLimits;
using Cdns.Infrastructure.Tests.Email;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cdns.Infrastructure.Tests.Activity;

/// <summary>The logger itself: row shape, sanitising, and never throwing.</summary>
public class MemberActivityLoggerTests
{
    [Fact]
    public async Task WritesOneRow_WithOnlyIpUserAgentAndReason()
    {
        var db = TestHelpers.CreateDb(ActivityTestDoubles.NewDbName());
        await using var _db = db;
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("10.1.2.3");
        context.Request.Headers.UserAgent = "TestAgent/1.0";
        var logger = ActivityTestDoubles.RealLogger(db, new HttpContextAccessor { HttpContext = context });

        await logger.LogAsync(7, MemberActivityEvent.LoginFailed, "LoginService.LoginAsync", "WrongPassword");

        var row = Assert.Single(db.MemberActivityLogs);
        Assert.Equal(7, row.MemberId);
        Assert.Equal("LoginFailed", row.Activity);
        Assert.Equal("LoginService.LoginAsync", row.StoredProcedureName);
        Assert.NotNull(row.LogDateTime);
        Assert.True(DateTimeOffset.UtcNow - row.LogDateTime!.Value < TimeSpan.FromMinutes(1));

        using var json = JsonDocument.Parse(row.ActivityJson!);
        var keys = json.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(k => k).ToArray();
        Assert.Equal(new[] { "ip", "reason", "userAgent" }, keys);
        Assert.Equal("10.1.2.3", json.RootElement.GetProperty("ip").GetString());
        Assert.Equal("TestAgent/1.0", json.RootElement.GetProperty("userAgent").GetString());
        Assert.Equal("WrongPassword", json.RootElement.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task TruncatesUserAgentTo256Characters()
    {
        var db = TestHelpers.CreateDb(ActivityTestDoubles.NewDbName());
        await using var _db = db;
        var context = new DefaultHttpContext();
        context.Request.Headers.UserAgent = new string('a', 400);
        var logger = ActivityTestDoubles.RealLogger(db, new HttpContextAccessor { HttpContext = context });

        await logger.LogAsync(1, MemberActivityEvent.Logout, "AuthEndpoints.Logout");

        using var json = JsonDocument.Parse(Assert.Single(db.MemberActivityLogs).ActivityJson!);
        Assert.Equal(256, json.RootElement.GetProperty("userAgent").GetString()!.Length);
    }

    [Fact]
    public async Task TruncatesOperationTo300Characters()
    {
        var db = TestHelpers.CreateDb(ActivityTestDoubles.NewDbName());
        await using var _db = db;
        var logger = ActivityTestDoubles.RealLogger(db);

        await logger.LogAsync(1, MemberActivityEvent.Logout, new string('o', 400));

        Assert.Equal(300, Assert.Single(db.MemberActivityLogs).StoredProcedureName!.Length);
    }

    [Fact]
    public async Task WhenStoreFails_DoesNotThrow()
    {
        var logger = new MemberActivityLogger(
            new ThrowingScopeFactory(), new HttpContextAccessor(), NullLogger<MemberActivityLogger>.Instance);

        var ex = await Record.ExceptionAsync(() =>
            logger.LogAsync(1, MemberActivityEvent.LoginSucceeded, "LoginService.LoginAsync"));

        Assert.Null(ex);
    }
}

/// <summary>Each Member account event writes one row, and a logger failure never changes the action.</summary>
public class MemberActivityEventTests
{
    private const string Email = "jane@x.lk";
    private const string Password = "Correct#Pass1";

    private static CdnsDbContext SeedMember(
        string email = Email, MemberType type = MemberType.Member, bool requiredEreg = false)
    {
        var db = TestHelpers.CreateDb(ActivityTestDoubles.NewDbName());
        var (hash, salt) = new Pbkdf2PasswordHasher().HashNewPassword(Password);
        db.MemberUsers.Add(new MemberUser
        {
            MemberId = 1,
            UserName = email,
            Password = hash,
            PasswordSalt = salt,
            MemberType = type,
            UserStatusType = UserStatusType.Active,
            RequiredEregVerification = requiredEreg,
            Member = new Member { MemberId = 1, Email = email, FirstName = "Jane", LastName = "Doe" },
        });
        db.SaveChanges();
        return db;
    }

    private sealed class StubEreg(bool ok) : IEregService
    {
        public Task<bool> ValidateMasterActivation(string username, string password) => Task.FromResult(ok);
    }

    private sealed class StubIssuer : IAuthResultIssuer
    {
        public Task<string> IssueAsync(long memberId, string userName, CancellationToken ct = default) =>
            Task.FromResult(Guid.NewGuid().ToString());
    }

    private static LoginService Login(CdnsDbContext db, IMemberActivityLogger logger, bool eregOk = false)
    {
        var cache = TestCache.Create();
        return new LoginService(db, new Pbkdf2PasswordHasher(), new StubEreg(eregOk), new StubIssuer(),
            cache, new AuthTicketStore(cache, TimeProvider.System), logger);
    }

    private static PasswordResetService Reset(CdnsDbContext db, IMemberActivityLogger logger, out OtpChallengeStore otp)
    {
        var cache = TestCache.Create();
        otp = new OtpChallengeStore(cache, TimeProvider.System);
        return new PasswordResetService(db, new Pbkdf2PasswordHasher(), new FakeMailService(result: true),
            cache, otp, NullLogger<PasswordResetService>.Instance, logger);
    }

    [Fact]
    public async Task LoginSucceeded_WritesOneRow()
    {
        var db = SeedMember();
        await using var _db = db;

        var result = await Login(db, ActivityTestDoubles.RealLogger(db)).LoginAsync(Email, Password);

        Assert.IsType<LoginResult.Success>(result);
        var row = Assert.Single(db.MemberActivityLogs);
        Assert.Equal("LoginSucceeded", row.Activity);
        Assert.Equal(1, row.MemberId);
    }

    [Fact]
    public async Task WrongPassword_WritesOneLoginFailedRow_WithReason()
    {
        var db = SeedMember();
        await using var _db = db;

        var result = await Login(db, ActivityTestDoubles.RealLogger(db)).LoginAsync(Email, "wrong");

        Assert.IsType<LoginResult.InvalidCredentials>(result);
        var row = Assert.Single(db.MemberActivityLogs);
        Assert.Equal("LoginFailed", row.Activity);
        Assert.Contains("WrongPassword", row.ActivityJson);
        Assert.DoesNotContain("wrong", row.ActivityJson);
    }

    [Fact]
    public async Task UnknownUser_WritesNothing()
    {
        var db = SeedMember();
        await using var _db = db;

        var result = await Login(db, ActivityTestDoubles.RealLogger(db)).LoginAsync("nobody@x.lk", "anything");

        Assert.IsType<LoginResult.InvalidCredentials>(result);
        Assert.Empty(db.MemberActivityLogs);
    }

    [Fact]
    public async Task FifthWrongPassword_WritesFailedThenLocked_AndLockoutIsUnchanged()
    {
        var db = SeedMember();
        await using var _db = db;
        var login = Login(db, ActivityTestDoubles.RealLogger(db));

        for (var i = 0; i < 5; i++)
            Assert.IsType<LoginResult.InvalidCredentials>(await login.LoginAsync(Email, "wrong"));

        var events = db.MemberActivityLogs.OrderBy(r => r.MemberActivityLogId).Select(r => r.Activity).ToList();
        Assert.Equal(new[] { "LoginFailed", "LoginFailed", "LoginFailed", "LoginFailed", "LoginFailed", "AccountLocked" },
            events);

        // A sixth attempt is still blocked, and blocked attempts are not logged.
        Assert.IsType<LoginResult.AccountLocked>(await login.LoginAsync(Email, Password));
        Assert.Equal(6, db.MemberActivityLogs.Count());
    }

    [Fact]
    public async Task EregRejected_WritesLoginFailedWithEregReason()
    {
        var db = SeedMember(type: MemberType.CompanyMasterMember, requiredEreg: true);
        await using var _db = db;

        var result = await Login(db, ActivityTestDoubles.RealLogger(db), eregOk: false).LoginAsync(Email, "wrong");

        Assert.IsType<LoginResult.InvalidCredentials>(result);
        var row = Assert.Single(db.MemberActivityLogs);
        Assert.Equal("LoginFailed", row.Activity);
        Assert.Contains("EregRejected", row.ActivityJson);
    }

    [Fact]
    public async Task LoggerFailure_DoesNotBreakLogin()
    {
        var db = SeedMember();
        await using var _db = db;
        var broken = new MemberActivityLogger(
            new ThrowingScopeFactory(), new HttpContextAccessor(), NullLogger<MemberActivityLogger>.Instance);

        var result = await Login(db, broken).LoginAsync(Email, Password);

        Assert.IsType<LoginResult.Success>(result);
        Assert.Empty(db.MemberActivityLogs);
    }

    [Fact]
    public async Task Logout_WritesOneRow_AndRemovesTheSession()
    {
        var db = SeedMember();
        await using var _db = db;
        var sessionId = Guid.NewGuid();
        db.MemberLoginSessions.Add(new MemberLoginSession
        {
            MemberId = 1, UserName = Email, SessionId = sessionId, LoginDateTime = DateTimeOffset.UtcNow,
        });
        db.SaveChanges();
        var context = new DefaultHttpContext();
        context.Request.Headers.Cookie = $"session_id={sessionId}";

        await AuthEndpoints.LogoutAsync(context, db, ActivityTestDoubles.RealLogger(db), CancellationToken.None);

        Assert.Empty(db.MemberLoginSessions);
        var row = Assert.Single(db.MemberActivityLogs);
        Assert.Equal("Logout", row.Activity);
        Assert.Equal(1, row.MemberId);
    }

    [Fact]
    public async Task Logout_WithoutSession_WritesNothing()
    {
        var db = SeedMember();
        await using var _db = db;

        await AuthEndpoints.LogoutAsync(new DefaultHttpContext(), db,
            ActivityTestDoubles.RealLogger(db), CancellationToken.None);

        Assert.Empty(db.MemberActivityLogs);
    }

    [Fact]
    public async Task PasswordResetRequested_WritesOneRow()
    {
        var db = SeedMember();
        await using var _db = db;
        var reset = Reset(db, ActivityTestDoubles.RealLogger(db), out _);

        await reset.SendOtpAsync(Email);

        var row = Assert.Single(db.MemberActivityLogs);
        Assert.Equal("PasswordResetRequested", row.Activity);
        Assert.Equal(1, row.MemberId);
        Assert.DoesNotContain("@", row.ActivityJson ?? "");
    }

    [Fact]
    public async Task PasswordReset_WritesOneRow_AndWrongCodeWritesNothing()
    {
        var db = SeedMember();
        await using var _db = db;
        var reset = Reset(db, ActivityTestDoubles.RealLogger(db), out var otp);
        await reset.SendOtpAsync(Email);
        var code = otp.Issue(AuthCacheKeys.ResetOtp(Email));

        var wrong = await reset.ResetPasswordAsync(Email, "000000", "New#Pass456");
        Assert.IsType<ResetPasswordResult.InvalidOtp>(wrong);
        Assert.Equal(0, db.MemberActivityLogs.Count(r => r.Activity == "PasswordReset"));

        var ok = await reset.ResetPasswordAsync(Email, code.ToString(), "New#Pass456");
        Assert.IsType<ResetPasswordResult.Success>(ok);
        Assert.Equal(1, db.MemberActivityLogs.Count(r => r.Activity == "PasswordReset"));
    }
}
