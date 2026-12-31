using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Cdns.Api.Authentication;
using Cdns.Api.Controllers;
using Cdns.Application.Feature.Profile;
using Cdns.Application.Interfaces;
using Cdns.Application.Security;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Entities.MemberSignupTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Cdns.Infrastructure.Services.Profile;
using Cdns.Infrastructure.Tests.Activity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Cdns.Infrastructure.Tests;

/// <summary>Settings: people change their own first name, last name, mobile and designation.</summary>
public class ProfileDetailsTests
{
    private const long Me = 1;
    private const long Other = 2;

    private static readonly UpdateDetailsRequest Valid = new("Janet", "Smith-Jones", "+94771234567", "Senior Clerk");

    private static async Task<CdnsDbContext> SeedAsync(MemberType type = MemberType.Member, string? dbName = null)
    {
        var db = TestHelpers.CreateDb(dbName ?? ActivityTestDoubles.NewDbName());
        foreach (var id in new[] { Me, Other })
            db.MemberUsers.Add(new MemberUser
            {
                MemberId = id, UserName = $"user{id}@x.lk", Password = "hash", PasswordSalt = "salt",
                MemberType = type, UserStatusType = UserStatusType.Active,
                Member = new Member
                {
                    MemberId = id, MemberType = type, FirstName = "Jane", LastName = "Doe",
                    Email = $"user{id}@x.lk", NotificationEmail = $"alerts{id}@x.lk",
                    Mobile = "0771234567", Nic = "123456789V", Designation = "Clerk",
                },
            });
        await db.SaveChangesAsync();
        return db;
    }

    private static ProfileService Service(CdnsDbContext db, IMemberActivityLogger? activity = null) =>
        LockoutTestKit.Profile(db, Me, activity ?? ActivityTestDoubles.RealLogger(db), LockoutTestKit.Store(db));

    private static Task<Member> MemberAsync(CdnsDbContext db, long id) =>
        db.Members.AsNoTracking().SingleAsync(m => m.MemberId == id);

    // ── Saving ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(MemberType.Member)]
    [InlineData(MemberType.CompanyMasterMember)]
    public async Task ValidDetails_AreCleanedAndSaved_AndNothingElseChanges(MemberType type)
    {
        await using var db = await SeedAsync(type);

        var result = await Service(db).UpdateDetailsAsync(
            new("  Janet ", " Smith-Jones ", " +94 77 123 4567 ", "  Senior Clerk  "));

        Assert.Equal(
            new UpdateDetailsResult.Success("Janet", "Smith-Jones", "Janet Smith-Jones", "+94771234567", "Senior Clerk"),
            result);
        var me = await MemberAsync(db, Me);
        Assert.Equal(("Janet", "Smith-Jones", "+94771234567", "Senior Clerk"),
            (me.FirstName, me.LastName, me.Mobile, me.Designation));
        Assert.Equal(("user1@x.lk", "alerts1@x.lk", "123456789V", type),
            (me.Email, me.NotificationEmail, me.Nic, me.MemberType));
        Assert.Equal("user1@x.lk", (await db.MemberUsers.AsNoTracking().SingleAsync(u => u.MemberId == Me)).UserName);

        var other = await MemberAsync(db, Other);
        Assert.Equal(("Jane", "Doe", "0771234567", "Clerk"),
            (other.FirstName, other.LastName, other.Mobile, other.Designation));
    }

    // ── Validation ────────────────────────────────────────────────────────────

    public static TheoryData<UpdateDetailsRequest, string, string> InvalidDetails => new()
    {
        { Valid with { FirstName = " " }, "InvalidName", "firstName" },
        { Valid with { FirstName = null }, "InvalidName", "firstName" },
        { Valid with { FirstName = "J4ne" }, "InvalidName", "firstName" },
        { Valid with { FirstName = new string('a', 51) }, "InvalidName", "firstName" },
        { Valid with { LastName = "" }, "InvalidName", "lastName" },
        { Valid with { LastName = "Doe<b>" }, "InvalidName", "lastName" },
        { Valid with { FirstName = "Mary\tAnn" }, "InvalidName", "firstName" },
        { Valid with { LastName = "De\nSilva" }, "InvalidName", "lastName" },
        { Valid with { Mobile = null }, "InvalidMobile", "mobile" },
        { Valid with { Mobile = "1234567" }, "InvalidMobile", "mobile" },
        { Valid with { Mobile = "1234567890123456" }, "InvalidMobile", "mobile" },
        { Valid with { Mobile = "077-1234567" }, "InvalidMobile", "mobile" },
        { Valid with { Designation = "  " }, "InvalidDesignation", "designation" },
        { Valid with { Designation = null }, "InvalidDesignation", "designation" },
        { Valid with { Designation = new string('a', 101) }, "InvalidDesignation", "designation" },
        { Valid with { Designation = "Cle\0rk" }, "InvalidDesignation", "designation" },
        { Valid with { Designation = "Senior\tClerk" }, "InvalidDesignation", "designation" },
        { Valid with { Designation = "Senior\nClerk" }, "InvalidDesignation", "designation" },
    };

    [Theory]
    [MemberData(nameof(InvalidDetails))]
    public async Task InvalidField_IsNamed_AndNothingIsSavedOrRecorded(
        UpdateDetailsRequest request, string code, string field)
    {
        await using var db = await SeedAsync();

        var result = await Service(db).UpdateDetailsAsync(request);

        Assert.Equal(new UpdateDetailsResult.ValidationError(code, field), result);
        var me = await MemberAsync(db, Me);
        Assert.Equal(("Jane", "Doe", "0771234567", "Clerk"), (me.FirstName, me.LastName, me.Mobile, me.Designation));
        Assert.Empty(db.MemberActivityLogs);
    }

    [Theory]
    [InlineData("Clerk\0")]
    [InlineData("Senior\u007FClerk")]
    [InlineData("Senior\u0085Clerk")]
    [InlineData("Senior\r\nClerk")]
    public void ControlCharactersInDesignation_AreRefused_ByTheRuleEveryFormShares(string designation)
    {
        (string, string)? expected = ("InvalidDesignation", "designation");

        Assert.Equal(expected, ProfileValidator.ValidateDetails("Jane", "Doe", "0771234567", designation));
        Assert.Equal(expected, ProfileValidator.ValidateProfile("Jane", "Doe", "0771234567", "123456789V", designation));
        Assert.Equal(expected, ProfileValidator.ValidateSignup(
            "Jane", "Doe", "jane@x.lk", "0771234567", "123456789V", designation, agreeToTerms: true));
    }

    [Theory]
    [InlineData("Manager (Imports & Exports) / 2")]
    [InlineData("කළමනාකරු")]
    public void OrdinaryDesignations_AreStillAccepted(string designation) =>
        Assert.Null(ProfileValidator.ValidateDetails("Jane", "Doe", "0771234567", designation));

    [Theory]
    [InlineData("Mary\tAnn")]
    [InlineData("Mary\nAnn")]
    [InlineData("Mary\r\nAnn")]
    [InlineData("Mary\u000BAnn")]
    [InlineData("Mary\u2028Ann")]
    public void TabsAndLineBreaksInNames_AreRefused_ByTheRuleEveryFormShares(string name)
    {
        (string, string)? first = ("InvalidName", "firstName");
        (string, string)? last = ("InvalidName", "lastName");

        Assert.Equal(first, ProfileValidator.ValidateDetails(name, "Doe", "0771234567", "Clerk"));
        Assert.Equal(last, ProfileValidator.ValidateDetails("Jane", name, "0771234567", "Clerk"));
        Assert.Equal(first, ProfileValidator.ValidateProfile(name, "Doe", "0771234567", "123456789V", "Clerk"));
        Assert.Equal(last, ProfileValidator.ValidateProfile("Jane", name, "0771234567", "123456789V", "Clerk"));
        Assert.Equal(first, ProfileValidator.ValidateSignup(
            name, "Doe", "jane@x.lk", "0771234567", "123456789V", "Clerk", agreeToTerms: true));
        Assert.Equal(last, ProfileValidator.ValidateSignup(
            "Jane", name, "jane@x.lk", "0771234567", "123456789V", "Clerk", agreeToTerms: true));
    }

    [Theory]
    [InlineData("Mary Ann")]
    [InlineData("O'Brien-Smith Jr.")]
    public void OrdinaryNames_AreStillAccepted(string name) =>
        Assert.Null(ProfileValidator.ValidateDetails(name, name, "0771234567", "Clerk"));

    // ── Activity history ──────────────────────────────────────────────────────

    [Fact]
    public async Task History_ListsOnlyTheChangedFields_AndNoValues()
    {
        await using var db = await SeedAsync();

        await Service(db).UpdateDetailsAsync(new("Janet", "Doe", "0719999999", "Clerk"));

        var row = Assert.Single(db.MemberActivityLogs);
        Assert.Equal((Me, "PersonalDetailsChanged"), (row.MemberId, row.Activity));
        using var json = JsonDocument.Parse(row.ActivityJson!);
        Assert.Equal("firstName,mobile", json.RootElement.GetProperty("reason").GetString());
        foreach (var value in new[] { "Jane", "Janet", "0771234567", "0719999999" })
            Assert.DoesNotContain(value, row.ActivityJson);
    }

    [Fact]
    public async Task UnchangedDetails_Succeed_AndRecordNothing()
    {
        await using var db = await SeedAsync();
        var activity = new RecordingActivityLogger();

        var result = await Service(db, activity).UpdateDetailsAsync(new(" Jane ", "Doe", "077 123 4567", "Clerk"));

        Assert.IsType<UpdateDetailsResult.Success>(result);
        Assert.Empty(activity.Calls);
    }

    // ── Over HTTP: the real session handler, policy, routes and JSON binding ──

    [Theory]
    [InlineData("member", MemberType.Member)]
    [InlineData("company", MemberType.CompanyMasterMember)]
    public async Task Put_ChangesTheSessionsAccount_WhateverTheRequestAsksFor(string portal, MemberType type)
    {
        var dbName = ActivityTestDoubles.NewDbName();
        await using var db = await SeedAsync(type, dbName);
        await using var app = await StartAsync(dbName);
        using var client = await SignedInClientAsync(app, db);

        using var response = await client.PutAsJsonAsync($"/api/{portal}/profile/details", new
        {
            firstName = "Janet", lastName = "Smith", mobile = "077 555 5555", designation = "Director",
            // None of these may have any effect.
            memberId = Other, userName = "x@evil.lk", email = "x@evil.lk", nic = "999999999V", memberType = 2,
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Janet Smith", body.GetProperty("fullName").GetString());
        Assert.Equal("0775555555", body.GetProperty("mobile").GetString());

        var me = await MemberAsync(db, Me);
        Assert.Equal(("Janet", "user1@x.lk", "123456789V", type), (me.FirstName, me.Email, me.Nic, me.MemberType));
        Assert.Equal("user1@x.lk", (await db.MemberUsers.AsNoTracking().SingleAsync(u => u.MemberId == Me)).UserName);
        Assert.Equal("Jane", (await MemberAsync(db, Other)).FirstName);
    }

    [Fact]
    public async Task Put_InvalidField_Returns400_WithCodeAndField()
    {
        var dbName = ActivityTestDoubles.NewDbName();
        await using var db = await SeedAsync(dbName: dbName);
        await using var app = await StartAsync(dbName);
        using var client = await SignedInClientAsync(app, db);

        using var response = await client.PutAsJsonAsync("/api/member/profile/details", Valid with { Designation = "Cle\0rk" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("InvalidDesignation", body.GetProperty("code").GetString());
        Assert.Equal("designation", body.GetProperty("field").GetString());
    }

    [Fact]
    public async Task Put_WithoutASession_Returns401_AndChangesNothing()
    {
        var dbName = ActivityTestDoubles.NewDbName();
        await using var db = await SeedAsync(dbName: dbName);
        await using var app = await StartAsync(dbName);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };

        using var response = await client.PutAsJsonAsync("/api/member/profile/details", Valid);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Jane", (await MemberAsync(db, Me)).FirstName);
    }

    private static async Task<HttpClient> SignedInClientAsync(WebApplication app, CdnsDbContext db)
    {
        var session = SecretToken.New();
        db.MemberLoginSessions.Add(new MemberLoginSession
        {
            MemberId = Me, SessionIdHash = SecretToken.Hash(session)!, UserName = "user1@x.lk", LoginDateTime = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();

        var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        client.DefaultRequestHeaders.Add("Cookie", $"session_id={session}");
        return client;
    }

    /// <summary>In-process on loopback, with an in-memory database.</summary>
    private static async Task<WebApplication> StartAsync(string dbName)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllers().AddApplicationPart(typeof(MemberProfileController).Assembly);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddAuthentication(SessionCookieAuthHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, SessionCookieAuthHandler>(SessionCookieAuthHandler.SchemeName, _ => { });
        builder.Services.AddAuthorization(o =>
            o.AddPolicy("MemberOrMaster", p => p.RequireClaim("MemberType", "Member", "CompanyMasterMember")));
        builder.Services.AddScoped(_ => LockoutTestKit.OpenSameDb(dbName));
        builder.Services.AddScoped<ICurrentUser, CurrentUser>();
        // Only what changing the details uses; the password, photo and code services are not needed.
        builder.Services.AddScoped<IProfileService>(sp =>
        {
            var db = sp.GetRequiredService<CdnsDbContext>();
            return new ProfileService(db, sp.GetRequiredService<ICurrentUser>(), new Pbkdf2PasswordHasher(),
                storage: null!, sp.GetRequiredService<IHttpContextAccessor>(), ActivityTestDoubles.RealLogger(db),
                lockout: null!, otp: null!, codes: null!);
        });

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();
        return app;
    }
}
