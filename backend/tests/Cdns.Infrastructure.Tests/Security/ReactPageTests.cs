using System.Net;
using Cdns.Api.Security;
using RealApi = Cdns.Infrastructure.Tests.Security.DevEndpointTests.RealApi;

namespace Cdns.Infrastructure.Tests.Security;

/// <summary>
/// The API serving the React build from wwwroot. Runs the API's own Program in Production, with a
/// small stand-in for the build. No database: nothing here connects to one.
/// </summary>
[Collection(ClaimPostgresCollection.Name)] // RealApi is started by one test class at a time
public class ReactPageTests
{
    private const string NoDatabase = "Host=placeholder;Database=placeholder";
    private const string Page = "<!doctype html><title>stand-in page</title>";
    private const string Script = "console.log('stand-in script')";

    private static Task<RealApi> StartWithPageAsync() =>
        RealApi.StartAsync("Production", NoDatabase, ("index.html", Page), ("assets/app.js", Script));

    [Theory]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/login")]
    [InlineData("/AdminLogin")]
    [InlineData("/admin/employees/edit/12")]
    [InlineData("/member/requests/42")]
    [InlineData("/apiary")] // starts with "api" but is not under /api
    public async Task Page_addresses_return_the_page_uncached_with_the_page_policy(string path)
    {
        await using var api = await StartWithPageAsync();

        using var response = await api.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Page, await response.Content.ReadAsStringAsync());
        Assert.Equal("text/html", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("no-cache", response.Headers.GetValues("Cache-Control").Single());
        Assert.Equal(SecurityHeadersMiddleware.PageContentSecurityPolicy, Policy(response));
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
    }

    [Theory]
    [InlineData("/api")]
    [InlineData("/api/nothing")]
    [InlineData("/API/nothing")]
    [InlineData("/api/dev/cusdecs/auto-complete")]
    [InlineData("/assets/old-build.js")] // a missing file must not come back as the page
    public async Task Unknown_api_addresses_and_missing_files_are_404_with_the_strict_policy(string path)
    {
        await using var api = await StartWithPageAsync();

        using var response = await api.GetAsync(path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("", await response.Content.ReadAsStringAsync());
        Assert.Equal(SecurityHeadersMiddleware.ContentSecurityPolicy, Policy(response));
    }

    /// <summary>The page must not change what the API answers, so both setups are compared.</summary>
    [Theory]
    [InlineData("GET", "/api/auth/login", HttpStatusCode.MethodNotAllowed)] // POST only
    [InlineData("POST", "/api/nothing", HttpStatusCode.NotFound)]
    [InlineData("POST", "/api/dev/cusdecs/auto-complete", HttpStatusCode.NotFound)]
    [InlineData("POST", "/login", HttpStatusCode.NotFound)]
    public async Task The_page_does_not_change_other_answers(string method, string path, HttpStatusCode expected)
    {
        await using (var withPage = await StartWithPageAsync())
            Assert.Equal(expected, await withPage.SendAsync(new HttpMethod(method), path));

        await using var withoutPage = await RealApi.StartAsync("Production", NoDatabase);
        Assert.Equal(expected, await withoutPage.SendAsync(new HttpMethod(method), path));
    }

    [Fact]
    public async Task Api_health_and_script_responses_are_unchanged_and_keep_the_strict_policy()
    {
        await using var api = await StartWithPageAsync();

        using var me = await api.GetAsync("/api/auth/me");
        using var health = await api.GetAsync("/health");
        using var script = await api.GetAsync("/assets/app.js");

        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        Assert.Equal("Healthy", await health.Content.ReadAsStringAsync());
        Assert.Equal(Script, await script.Content.ReadAsStringAsync());
        Assert.False(script.Headers.Contains("Cache-Control"));
        Assert.All(new[] { me, health, script },
            r => Assert.Equal(SecurityHeadersMiddleware.ContentSecurityPolicy, Policy(r)));
    }

    [Fact]
    public async Task Without_wwwroot_the_API_starts_and_serves_no_page()
    {
        await using var api = await RealApi.StartAsync("Production", NoDatabase);

        Assert.Equal(HttpStatusCode.OK, await api.SendAsync(HttpMethod.Get, "/health"));
        Assert.Equal(HttpStatusCode.Unauthorized, await api.SendAsync(HttpMethod.Get, "/api/auth/me"));
        Assert.Equal(HttpStatusCode.NotFound, await api.SendAsync(HttpMethod.Get, "/"));
        Assert.Equal(HttpStatusCode.NotFound, await api.SendAsync(HttpMethod.Get, "/login"));
    }

    [Fact]
    public void Page_policy_never_allows_inline_or_evaluated_scripts()
    {
        var directives = SecurityHeadersMiddleware.PageContentSecurityPolicy.Split("; ");
        var scripts = Assert.Single(directives, d => d.StartsWith("script-src "));

        Assert.Equal("script-src 'self' https://challenges.cloudflare.com", scripts);
        Assert.Contains("default-src 'none'", directives);
        Assert.Contains("frame-ancestors 'none'", directives);
    }

    private static string Policy(HttpResponseMessage response) =>
        response.Headers.GetValues("Content-Security-Policy").Single();
}
