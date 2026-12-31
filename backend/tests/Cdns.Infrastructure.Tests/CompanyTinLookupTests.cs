using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using Cdns.Api.Controllers;
using Cdns.Domain.Entities.CompanySubscriptionManagement;
using Cdns.Infrastructure.Services.Subscriptions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Cdns.Infrastructure.Tests;

/// <summary>
/// GET /api/member/companies/lookup: the TIN must be exactly 9 digits. Runs over HTTP on
/// loopback with an in-memory database, so an empty or missing value is covered too.
/// </summary>
public class CompanyTinLookupTests
{
    private const string Path = "/api/member/companies/lookup";

    [Theory]
    [InlineData("123456789")]
    [InlineData("  123456789  ")] // spaces around it
    public async Task NineDigits_FindTheCompany_ByTheFirst9CharactersOfItsTin(string tin)
    {
        var (status, body) = await LookupAsync("?tin=" + Uri.EscapeDataString(tin));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(1, body.GetProperty("companyId").GetInt32());
        Assert.Equal("Lookup Corp", body.GetProperty("name").GetString());
        Assert.Equal("123456789ABC", body.GetProperty("tin").GetString());
    }

    [Theory]
    [InlineData("?tin=1")]                    // fewer
    [InlineData("?tin=12345678")]
    [InlineData("?tin=1234567890")]           // more
    [InlineData("?tin=123456789ABC")]
    [InlineData("?tin=12A3456789")]           // letters
    [InlineData("?tin=12345678A")]
    [InlineData("?tin=123%20456%20789")]      // spaces inside
    [InlineData("?tin=12345678%D9%A9")]       // a digit that is not 0-9 (Arabic-Indic nine)
    [InlineData("?tin=")]                     // empty
    [InlineData("?tin=%20%20%20")]
    [InlineData("")]                          // missing
    public async Task AnythingElse_IsRejectedWith400(string query)
    {
        var (status, body) = await LookupAsync(query);

        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("InvalidTin", body.GetProperty("code").GetString());
        Assert.Equal("tin", body.GetProperty("field").GetString());
    }

    [Theory]
    [InlineData("999999999")] // no company has it
    [InlineData("222222222")] // only a deleted company has it
    [InlineData("234567890")] // digits from the middle of a TIN
    public async Task NoMatch_Returns404(string tin)
    {
        var (status, body) = await LookupAsync("?tin=" + tin);

        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("CompanyNotFound", body.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("12A3456789")]
    [InlineData("12345678")]
    [InlineData("")]
    public async Task TheService_AlsoRejectsABadTin(string tin)
    {
        await using var db = TestHelpers.CreateDb(Guid.NewGuid().ToString());
        db.Companies.Add(new Company { CompanyId = 1, CompanyName = "Lookup Corp", TinNumber = "123456789" });
        await db.SaveChangesAsync();

        Assert.Null(await new MemberSubscriptionRequestService(db, new FakeCurrentUser(1)).LookupCompanyByTinAsync(tin));
    }

    private static async Task<(HttpStatusCode Status, JsonElement Body)> LookupAsync(string query)
    {
        await using var db = TestHelpers.CreateDb(Guid.NewGuid().ToString());
        db.Companies.AddRange(
            new Company { CompanyId = 1, CompanyName = "Lookup Corp", TinNumber = "123456789ABC" },
            new Company { CompanyId = 2, CompanyName = "Deleted Corp", TinNumber = "222222222", IsDeleted = true },
            new Company { CompanyId = 3, CompanyName = "Middle Corp", TinNumber = "555234567890" });
        await db.SaveChangesAsync();

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddControllers().AddApplicationPart(typeof(MemberController).Assembly).AddControllersAsServices();
        builder.Services.AddAuthentication("Test").AddScheme<AuthenticationSchemeOptions, SignedInMember>("Test", _ => { });
        builder.Services.AddAuthorization(o => o.AddPolicy("MemberOnly", p => p.RequireClaim("MemberType", "Member")));
        // Only what the lookup uses; the dashboard and subscription services are not needed.
        builder.Services.AddTransient(_ => new MemberController(
            dashboard: null!, subscriptions: null!, new MemberSubscriptionRequestService(db, new FakeCurrentUser(1))));

        await using var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        await app.StartAsync();

        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        using var response = await client.GetAsync(Path + query);
        return (response.StatusCode, await response.Content.ReadFromJsonAsync<JsonElement>());
    }

    private sealed class SignedInMember(
        IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim("MemberType", "Member")], Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(user, Scheme.Name)));
        }
    }
}
