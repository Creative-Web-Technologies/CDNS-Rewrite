using Cdns.Application.Auth;
using Cdns.Application.Email;
using Cdns.Application.Feature.Profile;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Cdns.Infrastructure.Tests.Activity;
using Cdns.Infrastructure.Tests.Email;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Cdns.Infrastructure.Tests.Auth;

/// <summary>
/// The sign-in code through the registrations the API uses, on PostgreSQL, with a new scope per
/// request. Only the mail service and the current user are replaced. Runs under the same conditions
/// as <see cref="LoginLockoutStorePostgresTests"/>.
/// </summary>
[Collection(ClaimPostgresCollection.Name)]
public class LoginOtpPostgresTests
{
    private const long MemberId = 1;
    private const string Email = "code@test";
    private const string Right = "Correct#Pass1";

    [ClaimPostgresFact]
    public async Task NoSessionRowOrCookie_BeforeTheRightCode()
    {
        await using var db = await SeedAsync();
        var mail = new FakeMailService(result: true);
        await using var app = Services(mail);
        var http = app.GetRequiredService<IHttpContextAccessor>();

        http.HttpContext = new DefaultHttpContext();
        var step = Assert.IsType<LoginResult.OtpRequired>(await LoginAsync(app, Right));
        await VerifyAsync(app, step.Ticket, Wrong(mail.Code));
        Assert.False(http.HttpContext.Response.Headers.ContainsKey("Set-Cookie"));
        Assert.Equal(0, await db.MemberLoginSessions.CountAsync());
        Assert.Equal(0, await db.MemberUserLoginDetails.CountAsync());

        Assert.IsType<LoginOtpResult.Success>(await VerifyAsync(app, step.Ticket, mail.Code));
        Assert.StartsWith("session_id=", http.HttpContext.Response.Headers.SetCookie.ToString());
        Assert.Equal(1, await db.MemberLoginSessions.CountAsync());
        Assert.Equal(1, await RowsAsync(db, "LoginSucceeded"));
        Assert.Equal((false, 0), await CounterAsync(db));
    }

    [ClaimPostgresFact]
    public async Task ParallelCorrectPasswords_GiveBackOnlyTheirOwnAttempts_AndNeverLock()
    {
        await using var db = await SeedAsync();
        await using var app = Services(new FakeMailService(result: true));
        await LoginAsync(app, "wrong");
        await LoginAsync(app, "wrong");

        await InParallel(30, _ => LoginAsync(app, Right));

        Assert.Equal((false, 2), await CounterAsync(db));
        Assert.Equal(0, await RowsAsync(db, "AccountLocked"));

        for (var i = 0; i < 6; i++)
            Assert.IsType<LoginResult.OtpRequired>(await LoginAsync(app, Right));
        Assert.Equal((false, 2), await CounterAsync(db));
    }

    [ClaimPostgresFact]
    public async Task WrongCodesOverSeveralSignIns_LockOnTheFifth()
    {
        await using var db = await SeedAsync();
        var mail = new FakeMailService(result: true);
        await using var app = Services(mail);

        for (var i = 1; i <= 5; i++)
        {
            var step = Assert.IsType<LoginResult.OtpRequired>(await LoginAsync(app, Right));
            var result = await VerifyAsync(app, step.Ticket, Wrong(mail.Code));
            Assert.Equal(i < 5 ? typeof(LoginOtpResult.InvalidCode) : typeof(LoginOtpResult.AccountLocked), result.GetType());
            Assert.Equal((i == 5, i), await CounterAsync(db));
        }

        Assert.Single(mail.Sent);
        Assert.IsType<LoginResult.AccountLocked>(await LoginAsync(app, Right));
        Assert.Equal(0, await db.MemberLoginSessions.CountAsync());
    }

    [ClaimPostgresTheory]
    [InlineData(1)] // one ticket sent many times
    [InlineData(4)] // several sign-ins sharing the code
    public async Task ParallelRightCodes_CreateOneSession(int ticketCount)
    {
        await using var db = await SeedAsync();
        var mail = new FakeMailService(result: true);
        await using var app = Services(mail);
        var tickets = new List<string>();
        for (var i = 0; i < ticketCount; i++)
            tickets.Add(Assert.IsType<LoginResult.OtpRequired>(await LoginAsync(app, Right)).Ticket);
        var code = mail.Code;

        var results = await InParallel(20, i => VerifyAsync(app, tickets[i % ticketCount], code));

        Assert.Single(results, r => r is LoginOtpResult.Success);
        Assert.Equal(1, await db.MemberLoginSessions.CountAsync());
        Assert.Equal(1, await RowsAsync(db, "LoginSucceeded"));
        Assert.False((await CounterAsync(db)).Locked);
    }

    [ClaimPostgresFact]
    public async Task ParallelWrongCodes_NeverGetMoreThanFiveTries()
    {
        await using var db = await SeedAsync();
        var mail = new FakeMailService(result: true);
        await using var app = Services(mail);
        var tickets = new List<string>();
        for (var i = 0; i < 20; i++)
            tickets.Add(Assert.IsType<LoginResult.OtpRequired>(await LoginAsync(app, Right)).Ticket);
        var wrong = Wrong(mail.Code);

        await InParallel(20, i => VerifyAsync(app, tickets[i], wrong));

        Assert.Equal((true, 5), await CounterAsync(db));
        Assert.Equal(5, await RowsAsync(db, "LoginFailed"));
        Assert.Equal(1, await RowsAsync(db, "AccountLocked"));
    }

    [ClaimPostgresFact]
    public async Task Settings_OnWithACode_OffWithThePassword_AndSignInFollows()
    {
        await using var db = await SeedAsync(on: false);
        var mail = new FakeMailService(result: true);
        await using var app = Services(mail);
        Assert.IsType<LoginResult.Success>(await LoginAsync(app, Right));

        Assert.IsType<SendLoginOtpSetupCodeResult.Sent>(
            await CallAsync(app, (IProfileService s) => s.SendLoginOtpSetupCodeAsync(Right)));
        Assert.False(await db.MemberUsers.Select(u => u.IsActiveOtp).SingleAsync());
        Assert.IsType<EnableLoginOtpResult.Success>(
            await CallAsync(app, (IProfileService s) => s.EnableLoginOtpAsync(mail.Code)));
        Assert.True(await db.MemberUsers.Select(u => u.IsActiveOtp).SingleAsync());
        Assert.IsType<LoginResult.OtpRequired>(await LoginAsync(app, Right));

        Assert.IsType<DisableLoginOtpResult.Success>(
            await CallAsync(app, (IProfileService s) => s.DisableLoginOtpAsync(Right)));
        Assert.IsType<LoginResult.Success>(await LoginAsync(app, Right));
        Assert.Equal(1, await RowsAsync(db, "LoginOtpEnabled"));
        Assert.Equal(1, await RowsAsync(db, "LoginOtpDisabled"));
    }

    // ── Setup ─────────────────────────────────────────────────────────────────

    private static string Wrong(string code) => code == "111111" ? "222222" : "111111";

    private static Task<T[]> InParallel<T>(int count, Func<int, Task<T>> request) =>
        Task.WhenAll(Enumerable.Range(0, count).Select(i => Task.Run(() => request(i))));

    private static Task<int> RowsAsync(CdnsDbContext db, string activity) =>
        db.MemberActivityLogs.CountAsync(r => r.Activity == activity);

    private static async Task<(bool Locked, int Used)> CounterAsync(CdnsDbContext db)
    {
        var user = await db.MemberUsers.AsNoTracking().SingleAsync();
        return (user.IsWrongAttempt, user.PasswordAttemptsUsed);
    }

    private static async Task<CdnsDbContext> SeedAsync(bool on = true)
    {
        var db = ClaimPgDatabase.OpenFresh(ClaimPgDatabase.ConnectionString());
        var (hash, salt) = new Pbkdf2PasswordHasher().HashNewPassword(Right);
        ClaimSeed.Member(db, MemberId, "Co", "De", Email, MemberType.Member);
        db.MemberUsers.Add(new MemberUser
        {
            MemberId = MemberId, UserName = Email, Password = hash, PasswordSalt = salt, IsActiveOtp = on,
            CreatedDateTime = DateTimeOffset.UtcNow, LastOtpGeneratedDateTime = DateTimeOffset.UtcNow,
            UserStatusType = UserStatusType.Active, MemberType = MemberType.Member,
        });
        await db.SaveChangesAsync();
        return db;
    }

    private static ServiceProvider Services(IMailService mail)
    {
        var environment = new TestEnvironment("Testing");
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Default"] = ClaimPgDatabase.ConnectionString(),
            ["Cdns:Storage:ProfileImagesPath"] = Path.Combine(Path.GetTempPath(), "cdns-tests"),
        }).Build();

        return new ServiceCollection()
            .AddLogging()
            .AddHttpContextAccessor()
            .AddSingleton<IConfiguration>(configuration)
            .AddSingleton<IHostEnvironment>(environment)
            .AddInfrastructure(configuration, environment)
            .AddSingleton(mail) // registered last, so it replaces the SMTP one
            .AddScoped<ICurrentUser>(_ => new FakeCurrentUser(MemberId))
            .BuildServiceProvider(validateScopes: true);
    }

    private static Task<LoginResult> LoginAsync(ServiceProvider app, string password) =>
        CallAsync(app, (ILoginService s) => s.LoginAsync(Email, password));

    private static Task<LoginOtpResult> VerifyAsync(ServiceProvider app, string ticket, string code) =>
        CallAsync(app, (ILoginOtpService s) => s.VerifyAsync(ticket, code));

    private static async Task<TResult> CallAsync<TService, TResult>(ServiceProvider app, Func<TService, Task<TResult>> call)
        where TService : notnull
    {
        await using var request = app.CreateAsyncScope();
        return await call(request.ServiceProvider.GetRequiredService<TService>());
    }
}
