using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Cdns.Api.Configuration;
using Cdns.Api.Controllers;
using Cdns.Api.Endpoints.Auth;
using Cdns.Api.Security;
using Cdns.Application.Auth;
using Cdns.Application.Interfaces;
using Cdns.Infrastructure.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using System.Reflection;

namespace Cdns.Infrastructure.Tests.Security;

/// <summary>
/// Rate limiting and security headers, tested in-process on loopback with no database.
/// The test host reproduces the Program.cs pipeline with the same extension methods.
/// Test-only middleware reads X-Test-Ip and X-Test-Identity so one client can act as many users or IPs.
/// </summary>
public class RateLimitingAndSecurityHeadersTests
{
    private const string Win = "60"; // long window so a test never straddles a window reset

    // ── 429 shape and Retry-After ──────────────────────────────────────────

    [Fact]
    public async Task Rejected_request_returns_429_with_retry_after_and_json_body()
    {
        await using var host = await TestHost.StartAsync(Config(("General:PermitLimit", "2")));

        Assert.Equal(HttpStatusCode.OK, (await host.GetAsync("/general")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.GetAsync("/general")).StatusCode);

        using var response = await host.GetAsync("/general");
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);

        var retryAfter = int.Parse(response.Headers.GetValues("Retry-After").Single());
        Assert.InRange(retryAfter, 1, 60);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("RateLimited", body.GetProperty("code").GetString());
        Assert.Equal(retryAfter, body.GetProperty("retryAfterSeconds").GetInt32());
        Assert.Matches(@"^Too many requests\. Try again in \d+ seconds\.$", body.GetProperty("message").GetString());
    }

    // ── Keying ─────────────────────────────────────────────────────────────

    [Fact]
    public async Task Two_users_on_one_IP_are_limited_separately()
    {
        await using var host = await TestHost.StartAsync(Config(("General:PermitLimit", "2")));

        Assert.Equal(HttpStatusCode.OK, (await host.GetAsync("/general", identity: "member:1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.GetAsync("/general", identity: "member:1")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await host.GetAsync("/general", identity: "member:1")).StatusCode);

        // A different user from the same IP still has a full allowance.
        Assert.Equal(HttpStatusCode.OK, (await host.GetAsync("/general", identity: "member:2")).StatusCode);
    }

    [Fact]
    public async Task Two_IPs_are_limited_separately()
    {
        await using var host = await TestHost.StartAsync(Config(("General:PermitLimit", "2")));

        Assert.Equal(HttpStatusCode.OK, (await host.GetAsync("/general", ip: "10.0.0.1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.GetAsync("/general", ip: "10.0.0.1")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await host.GetAsync("/general", ip: "10.0.0.1")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await host.GetAsync("/general", ip: "10.0.0.2")).StatusCode);
    }

    [Fact]
    public async Task Admin_and_Member_with_the_same_number_are_limited_separately()
    {
        await using var host = await TestHost.StartAsync(Config(("General:PermitLimit", "2")));

        Assert.Equal(HttpStatusCode.OK, (await host.GetAsync("/general", identity: "admin:5")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.GetAsync("/general", identity: "admin:5")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await host.GetAsync("/general", identity: "admin:5")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await host.GetAsync("/general", identity: "member:5")).StatusCode);
    }

    // ── Counting rules ─────────────────────────────────────────────────────

    [Fact]
    public async Task Unauthenticated_401_responses_are_counted()
    {
        await using var host = await TestHost.StartAsync(Config(("General:PermitLimit", "2")));

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.GetAsync("/unauthorized")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.GetAsync("/unauthorized")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await host.GetAsync("/unauthorized")).StatusCode);
    }

    [Fact]
    public async Task Health_is_exempt_from_the_general_limit()
    {
        await using var host = await TestHost.StartAsync(Config(("General:PermitLimit", "1")));

        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.OK, (await host.GetAsync("/health")).StatusCode);
    }

    [Fact]
    public async Task Enabled_false_turns_off_all_limits()
    {
        await using var host = await TestHost.StartAsync(Config(("Enabled", "false"), ("General:PermitLimit", "1")));

        for (var i = 0; i < 3; i++)
            Assert.Equal(HttpStatusCode.OK, (await host.GetAsync("/general")).StatusCode);
    }

    // ── Headers on 200, 400 and 429 ────────────────────────────────────────

    [Fact]
    public async Task Security_headers_are_present_on_200_400_and_429()
    {
        await using var host = await TestHost.StartAsync(Config(("General:PermitLimit", "3")));

        using var ok = await host.GetAsync("/general");
        using var bad = await host.GetAsync("/bad");
        using var ok2 = await host.GetAsync("/general");
        using var limited = await host.GetAsync("/general");

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal(HttpStatusCode.OK, ok2.StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);

        AssertSecurityHeaders(ok);
        AssertSecurityHeaders(bad);
        AssertSecurityHeaders(limited);
    }

    // ── Config validation ──────────────────────────────────────────────────

    [Theory]
    [InlineData("General:PermitLimit", "0")]
    [InlineData("General:WindowSeconds", "-1")]
    [InlineData("Login:PermitLimit", "0")]
    public async Task Zero_or_negative_limits_fail_startup(string key, string value)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.Configuration.AddInMemoryCollection(Config((key, value)));
        builder.Services.AddCdnsRateLimiting(builder.Configuration);
        var app = builder.Build();

        await Assert.ThrowsAsync<OptionsValidationException>(() => app.StartAsync());
        await app.DisposeAsync();
    }

    [Fact]
    public void Validator_reports_every_bad_rule()
    {
        var options = new RateLimitingOptions
        {
            General = new RateLimitRule { PermitLimit = 0, WindowSeconds = -1 },
        };
        var result = new RateLimitingOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures, f => f.Contains("General:PermitLimit"));
        Assert.Contains(result.Failures, f => f.Contains("General:WindowSeconds"));
    }

    [Fact]
    public void Hsts_days_must_be_positive()
    {
        var result = new SecurityHeadersOptionsValidator().Validate(null, new SecurityHeadersOptions { HstsMaxAgeDays = 0 });
        Assert.True(result.Failed);
    }

    // ── Endpoint policies ──────────────────────────────────────────────────

    [Fact]
    public void Anonymous_auth_endpoints_carry_their_policies()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
        builder.Services.AddCdnsRateLimiting(builder.Configuration);

        // Mapping only resolves the handler parameter types, so stub them. Nothing is ever invoked,
        // and the DbContext is in-memory, so no connection is made.
        builder.Services.AddSingleton<ILoginService>(_ => throw new NotSupportedException("mapping only"));
        builder.Services.AddSingleton<ILoginOtpService>(_ => throw new NotSupportedException("mapping only"));
        builder.Services.AddSingleton<IMasterActivationService>(_ => throw new NotSupportedException("mapping only"));
        builder.Services.AddSingleton<IPasswordResetService>(_ => throw new NotSupportedException("mapping only"));
        builder.Services.AddSingleton<IProfileImageStorage>(_ => throw new NotSupportedException("mapping only"));
        builder.Services.AddSingleton<IMemberActivityLogger>(_ => throw new NotSupportedException("mapping only"));
        builder.Services.AddDbContext<CdnsDbContext>(o => o.UseInMemoryDatabase("policy-mapping-only"));

        var app = builder.Build();
        app.MapAuthEndpoints();

        var endpoints = ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .ToList();

        AssertPolicy(endpoints, "/api/auth/login", "POST", RateLimitPolicies.Login);
        AssertPolicy(endpoints, "/api/auth/login/verify-otp", "POST", RateLimitPolicies.LoginCode);
        AssertPolicy(endpoints, "/api/auth/login/resend-otp", "POST", RateLimitPolicies.LoginCode);
        AssertPolicy(endpoints, "/api/auth/master-activation/profile", "POST", RateLimitPolicies.Activation);
        AssertPolicy(endpoints, "/api/auth/master-activation/password", "POST", RateLimitPolicies.Activation);
        AssertPolicy(endpoints, "/api/auth/password-reset/forgot-password", "POST", RateLimitPolicies.ForgotPassword);
        AssertPolicy(endpoints, "/api/auth/password-reset/verify-otp", "POST", RateLimitPolicies.PasswordResetCode);
        AssertPolicy(endpoints, "/api/auth/password-reset/reset-password", "POST", RateLimitPolicies.PasswordResetCode);
    }

    [Theory]
    [InlineData(nameof(SignupController.VerifyTin))]
    [InlineData(nameof(SignupController.Register))]
    [InlineData(nameof(SignupController.VerifyOtp))]
    [InlineData(nameof(SignupController.SetPassword))]
    public void Signup_actions_carry_the_signup_policy(string action)
    {
        var attribute = typeof(SignupController).GetMethod(action)!.GetCustomAttribute<EnableRateLimitingAttribute>();
        Assert.NotNull(attribute);
        Assert.Equal(RateLimitPolicies.SignupSteps, attribute!.PolicyName);
    }

    // ── Partition keys ─────────────────────────────────────────────────────

    [Fact]
    public void Member_key_uses_the_name_identifier_claim()
    {
        var user = Principal("test", new Claim(ClaimTypes.NameIdentifier, "7"), new Claim("MemberType", "Member"));
        Assert.Equal("member:7", RateLimitKeys.PartitionKey(user, "1.2.3.4"));
    }

    [Fact]
    public void Admin_key_uses_the_sub_claim_and_differs_from_member_key_with_same_number()
    {
        var admin = Principal("test", new Claim("sub", "7"));
        var member = Principal("test", new Claim(ClaimTypes.NameIdentifier, "7"), new Claim("MemberType", "Member"));

        Assert.Equal("admin:7", RateLimitKeys.PartitionKey(admin, "1.2.3.4"));
        Assert.NotEqual(RateLimitKeys.PartitionKey(admin, "1.2.3.4"), RateLimitKeys.PartitionKey(member, "1.2.3.4"));
    }

    [Fact]
    public void Anonymous_and_unusable_principals_fall_back_to_the_IP()
    {
        Assert.Equal("ip:1.2.3.4", RateLimitKeys.PartitionKey(null, "1.2.3.4"));

        // Signed in as a Member but with no ID claim.
        var noId = Principal("test", new Claim("MemberType", "Member"));
        Assert.Equal("ip:1.2.3.4", RateLimitKeys.PartitionKey(noId, "1.2.3.4"));

        // Claims present but not authenticated.
        var unauthenticated = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("sub", "7") }));
        Assert.Equal("ip:1.2.3.4", RateLimitKeys.PartitionKey(unauthenticated, "1.2.3.4"));
    }

    // ── HSTS ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task Hsts_is_sent_in_production_over_https_for_a_real_host()
    {
        var header = await RunHstsAsync(Environments.Production, "https", "api.cdns.example");
        Assert.Equal("max-age=2592000", header);
    }

    [Fact]
    public async Task Hsts_is_absent_in_development()
    {
        Assert.Null(await RunHstsAsync(Environments.Development, "https", "api.cdns.example"));
    }

    [Fact]
    public async Task Hsts_is_absent_for_localhost_in_production()
    {
        Assert.Null(await RunHstsAsync(Environments.Production, "https", "localhost"));
    }

    // ── helpers ────────────────────────────────────────────────────────────

    private static async Task<string?> RunHstsAsync(string environment, string scheme, string host)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.Services.AddCdnsSecurityHeaders(builder.Configuration);
        var app = builder.Build();

        var pipeline = new ApplicationBuilder(app.Services);
        pipeline.UseCdnsHsts(app.Environment);
        pipeline.Run(_ => Task.CompletedTask);

        var context = new DefaultHttpContext();
        context.Request.Scheme = scheme;
        context.Request.Host = new HostString(host);
        await pipeline.Build()(context);

        var value = context.Response.Headers["Strict-Transport-Security"].ToString();
        return value.Length > 0 ? value : null;
    }

    private static void AssertSecurityHeaders(HttpResponseMessage response)
    {
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("strict-origin-when-cross-origin", response.Headers.GetValues("Referrer-Policy").Single());
        Assert.Equal("DENY", response.Headers.GetValues("X-Frame-Options").Single());
        Assert.Equal(SecurityHeadersMiddleware.PermissionsPolicy, response.Headers.GetValues("Permissions-Policy").Single());
        Assert.Equal(SecurityHeadersMiddleware.ContentSecurityPolicy,
            response.Headers.GetValues("Content-Security-Policy").Single());
    }

    private static void AssertPolicy(IEnumerable<RouteEndpoint> endpoints, string path, string method, string policy)
    {
        var endpoint = endpoints.Single(e =>
            e.RoutePattern.RawText == path &&
            (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains(method) ?? false));

        Assert.Equal(policy, endpoint.Metadata.OfType<EnableRateLimitingAttribute>().Single().PolicyName);
    }

    private static ClaimsPrincipal Principal(string authenticationType, params Claim[] claims) =>
        new(new ClaimsIdentity(claims, authenticationType));

    /// <summary>Default values for every test, with the given overrides applied on top.</summary>
    private static Dictionary<string, string?> Config(params (string Key, string Value)[] overrides)
    {
        var values = new Dictionary<string, string?>
        {
            ["RateLimiting:Enabled"] = "true",
            ["RateLimiting:General:PermitLimit"] = "100",
            ["RateLimiting:General:WindowSeconds"] = Win,
            ["RateLimiting:Login:PermitLimit"] = "30",
            ["RateLimiting:Login:WindowSeconds"] = Win,
            ["RateLimiting:SignupSteps:PermitLimit"] = "30",
            ["RateLimiting:SignupSteps:WindowSeconds"] = Win,
            ["RateLimiting:ForgotPassword:PermitLimit"] = "10",
            ["RateLimiting:ForgotPassword:WindowSeconds"] = "900",
            ["RateLimiting:PasswordResetCode:PermitLimit"] = "30",
            ["RateLimiting:PasswordResetCode:WindowSeconds"] = Win,
            ["RateLimiting:Activation:PermitLimit"] = "20",
            ["RateLimiting:Activation:WindowSeconds"] = Win,
        };

        // Overrides are relative to the RateLimiting section, for example ("General:PermitLimit", "2").
        foreach (var (key, value) in overrides)
            values["RateLimiting:" + key] = value;

        return values;
    }

    /// <summary>
    /// A real Kestrel server on 127.0.0.1 with the same pipeline order as Program.cs, minus the
    /// database and the auth schemes. Test-only middleware sets the IP and the user from headers.
    /// </summary>
    private sealed class TestHost : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private readonly HttpClient _client;

        private TestHost(WebApplication app, HttpClient client)
        {
            _app = app;
            _client = client;
        }

        public static async Task<TestHost> StartAsync(Dictionary<string, string?> config)
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Production });
            builder.Configuration.AddInMemoryCollection(config);
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddCdnsRateLimiting(builder.Configuration);
            builder.Services.AddCdnsSecurityHeaders(builder.Configuration);
            builder.Services.AddHealthChecks();

            var app = builder.Build();

            app.UseCdnsSecurityHeaders();
            app.Use(async (HttpContext context, Func<Task> next) =>
            {
                if (context.Request.Headers.TryGetValue("X-Test-Ip", out var ip) &&
                    IPAddress.TryParse(ip.ToString(), out var address))
                {
                    context.Connection.RemoteIpAddress = address;
                }

                var identity = context.Request.Headers["X-Test-Identity"].ToString();
                if (identity.StartsWith("admin:", StringComparison.Ordinal))
                {
                    context.User = Principal("test", new Claim("sub", identity["admin:".Length..]));
                }
                else if (identity.StartsWith("member:", StringComparison.Ordinal))
                {
                    context.User = Principal("test",
                        new Claim(ClaimTypes.NameIdentifier, identity["member:".Length..]),
                        new Claim("MemberType", "Member"));
                }

                await next();
            });

            app.UseRouting();
            app.UseRateLimiter();

            app.MapHealthChecks("/health");
            app.MapGet("/general", () => Results.Ok("ok"));
            app.MapGet("/bad", () => Results.BadRequest(new { code = "Bad" }));
            app.MapGet("/unauthorized", () => Results.Unauthorized());

            await app.StartAsync();

            var address = app.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses.First();
            return new TestHost(app, new HttpClient { BaseAddress = new Uri(address) });
        }

        public Task<HttpResponseMessage> GetAsync(string path, string? ip = null, string? identity = null)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, path);
            if (ip is not null) request.Headers.Add("X-Test-Ip", ip);
            if (identity is not null) request.Headers.Add("X-Test-Identity", identity);
            return _client.SendAsync(request);
        }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
