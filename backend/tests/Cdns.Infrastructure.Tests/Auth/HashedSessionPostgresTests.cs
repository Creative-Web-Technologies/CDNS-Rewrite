using System.Net;
using Cdns.Application.Auth;
using Cdns.Application.Email;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Cdns.Infrastructure.Tests.Email;
using Cdns.Infrastructure.Tests.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Cdns.Infrastructure.Tests.Auth;

/// <summary>
/// The browser holds the session id and the database only its hash. Signs in through the registered
/// services, then calls the real API over HTTP with different cookies.
/// </summary>
[Collection(ClaimPostgresCollection.Name)]
public class HashedSessionPostgresTests
{
    private const string Me = "/api/auth/me";
    private const string Email = "session@test";
    private const string Password = "Correct#Pass1";

    [ClaimPostgresTheory]
    [InlineData(MemberType.Member)]
    [InlineData(MemberType.CompanyMasterMember)]
    public async Task TheCookieSignsIn_AndTheStoredValueDoesNot(MemberType type)
    {
        await using var db = await SeedAsync(type);
        await using var app = Services();
        await using var api = await StartApiAsync();

        var id = await SignInAsync(app);
        var stored = await db.MemberLoginSessions.Select(s => s.SessionIdHash).SingleAsync();

        Assert.False(stored == id, "The raw session id is in the database.");
        Assert.True(stored == SecretToken.Hash(id), "The stored value is not the hash of the session id.");
        Assert.Equal(HttpStatusCode.OK, await api.SendAsync(HttpMethod.Get, Me, id));
        Assert.Equal(HttpStatusCode.Unauthorized, await api.SendAsync(HttpMethod.Get, Me, stored));
        Assert.Equal(HttpStatusCode.Unauthorized, await api.SendAsync(HttpMethod.Get, Me));
    }

    /// <summary>
    /// A row from before ids were hashed: the migration turns its uuid into the same 36 characters
    /// of text. It is recent and its member is active, so only the hashing refuses it.
    /// </summary>
    [ClaimPostgresFact]
    public async Task AnOldRawIdLeftInTheTable_NeverSignsAnyoneIn()
    {
        await using var db = await SeedAsync(MemberType.Member);
        var old = Guid.NewGuid();
        db.MemberLoginSessions.Add(new MemberLoginSession
        {
            MemberId = 1, UserName = Email, SessionIdHash = old.ToString(), LoginDateTime = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
        await using var api = await StartApiAsync();

        foreach (var cookie in new[] { old.ToString(), old.ToString().ToUpperInvariant(), old.ToString("N"), old.ToString("B") })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, await api.SendAsync(HttpMethod.Get, Me, cookie));
            Assert.Equal(HttpStatusCode.Unauthorized, await api.SendAsync(HttpMethod.Get, "/api/member/profile", cookie));
        }

        Assert.Equal(HttpStatusCode.OK, await api.SendAsync(HttpMethod.Post, "/api/auth/logout", old.ToString())); // harmless
    }

    [ClaimPostgresFact]
    public async Task Logout_EndsOnlyThatSession_AndPasswordResetEndsAll()
    {
        await using var db = await SeedAsync(MemberType.Member);
        var mail = new FakeMailService(result: true);
        await using var app = Services(mail);
        await using var api = await StartApiAsync();
        var (first, second, third) = (await SignInAsync(app), await SignInAsync(app), await SignInAsync(app));

        Assert.Equal(HttpStatusCode.OK, await api.SendAsync(HttpMethod.Post, "/api/auth/logout", first));

        Assert.Equal(HttpStatusCode.Unauthorized, await api.SendAsync(HttpMethod.Get, Me, first));
        Assert.Equal(HttpStatusCode.OK, await api.SendAsync(HttpMethod.Get, Me, second));
        Assert.Equal(2, await db.MemberLoginSessions.CountAsync());

        await using (var request = app.CreateAsyncScope())
        {
            var reset = request.ServiceProvider.GetRequiredService<IPasswordResetService>();
            await reset.SendOtpAsync(Email);
            Assert.IsType<ResetPasswordResult.Success>(await reset.ResetPasswordAsync(Email, mail.Code, "NewPass#123"));
        }

        Assert.Equal(HttpStatusCode.Unauthorized, await api.SendAsync(HttpMethod.Get, Me, second));
        Assert.Equal(HttpStatusCode.Unauthorized, await api.SendAsync(HttpMethod.Get, Me, third));
    }

    [ClaimPostgresFact]
    public async Task PasswordChange_KeepsThisDevice_AndEndsTheOthers()
    {
        await using var db = await SeedAsync(MemberType.Member);
        await using var app = Services();
        await using var api = await StartApiAsync();
        var (here, elsewhere) = (await SignInAsync(app), await SignInAsync(app));

        await api.TextAsync(HttpMethod.Post, "/api/member/profile/change-password", here,
            $$"""{"currentPassword":"{{Password}}","newPassword":"NewPass#123"}""");

        Assert.Equal(HttpStatusCode.OK, await api.SendAsync(HttpMethod.Get, Me, here));
        Assert.Equal(HttpStatusCode.Unauthorized, await api.SendAsync(HttpMethod.Get, Me, elsewhere));
    }

    [ClaimPostgresFact]
    public async Task ASessionOlderThan8Hours_IsRefused()
    {
        await using var db = await SeedAsync(MemberType.Member);
        await using var app = Services();
        await using var api = await StartApiAsync();
        var id = await SignInAsync(app);

        await db.MemberLoginSessions.ExecuteUpdateAsync(s => s.SetProperty(x => x.LoginDateTime, DateTimeOffset.UtcNow.AddHours(-7.9)));
        Assert.Equal(HttpStatusCode.OK, await api.SendAsync(HttpMethod.Get, Me, id));

        await db.MemberLoginSessions.ExecuteUpdateAsync(s => s.SetProperty(x => x.LoginDateTime, DateTimeOffset.UtcNow.AddHours(-8.1)));
        Assert.Equal(HttpStatusCode.Unauthorized, await api.SendAsync(HttpMethod.Get, Me, id));
    }

    /// <summary>The lookup made on every request, as Entity Framework writes it.</summary>
    [ClaimPostgresFact]
    public async Task TheLookupUsesTheUniqueIndex()
    {
        await using var db = await SeedAsync(MemberType.Member);
        var hash = SecretToken.Hash("any")!;
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("SET enable_seqscan = off"); // the test table is tiny

        await using var command = db.MemberLoginSessions.Where(s => s.SessionIdHash == hash).Take(1).CreateDbCommand();
        command.CommandText = "EXPLAIN " + command.CommandText;
        var plan = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync())
            while (await reader.ReadAsync()) plan.Add(reader.GetString(0));

        Assert.Contains(plan, line => line.Contains("Index Scan using ix_member_login_sessions_session_id"));
        Assert.Contains(plan, line => line.Contains("Index Cond") && line.Contains("session_id"));
        await db.Database.ExecuteSqlRawAsync("RESET enable_seqscan");
    }

    // Not Development, so the API adds no seed data.
    private static Task<DevEndpointTests.RealApi> StartApiAsync() =>
        DevEndpointTests.RealApi.StartAsync("Testing", ClaimPgDatabase.ConnectionString());

    /// <summary>Signs in and returns the id from the cookie sent to the browser.</summary>
    private static async Task<string> SignInAsync(ServiceProvider app)
    {
        var http = app.GetRequiredService<IHttpContextAccessor>();
        http.HttpContext = new DefaultHttpContext();
        await using var request = app.CreateAsyncScope();
        Assert.IsType<LoginResult.Success>(
            await request.ServiceProvider.GetRequiredService<ILoginService>().LoginAsync(Email, Password));
        var cookie = http.HttpContext.Response.Headers.SetCookie.ToString();
        return cookie["session_id=".Length..cookie.IndexOf(';')];
    }

    private static async Task<CdnsDbContext> SeedAsync(MemberType type)
    {
        var db = ClaimPgDatabase.OpenFresh(ClaimPgDatabase.ConnectionString());
        var (hash, salt) = new Pbkdf2PasswordHasher().HashNewPassword(Password);
        ClaimSeed.Member(db, 1, "Ses", "Sion", Email, type);
        db.MemberUsers.Add(new MemberUser
        {
            MemberId = 1, UserName = Email, Password = hash, PasswordSalt = salt,
            CreatedDateTime = DateTimeOffset.UtcNow, LastOtpGeneratedDateTime = DateTimeOffset.UtcNow,
            UserStatusType = UserStatusType.Active, MemberType = type,
        });
        await db.SaveChangesAsync();
        return db;
    }

    private static ServiceProvider Services(IMailService? mail = null)
    {
        var environment = new TestEnvironment("Testing");
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Default"] = ClaimPgDatabase.ConnectionString(),
        }).Build();

        return new ServiceCollection()
            .AddLogging()
            .AddHttpContextAccessor()
            .AddSingleton<IConfiguration>(configuration)
            .AddSingleton<IHostEnvironment>(environment)
            .AddInfrastructure(configuration, environment)
            .AddSingleton(mail ?? new FakeMailService(result: true))
            .BuildServiceProvider(validateScopes: true);
    }
}
