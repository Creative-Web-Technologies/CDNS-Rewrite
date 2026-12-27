using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Cdns.Api.Controllers;
using Cdns.Api.Endpoints.Auth;
using Cdns.Api.Filters;
using Cdns.Application.Auth;
using Cdns.Application.Interfaces;
using Cdns.Application.Security;
using Cdns.Infrastructure.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Cdns.Infrastructure.Tests;

/// <summary>
/// Turnstile wiring: the MVC resource filter (signup verify-tin only) and the endpoint
/// filter (login and forgot-password only). Later steps of each flow must not require it. A fake verifier is used throughout; no database or network is touched.
/// </summary>
public class TurnstileResourceFilterTests
{
    private sealed class FakeVerifier : ICloudflareTurnstileVerifier
    {
        public bool Result { get; init; }
        public Exception? Throw { get; init; }
        public int Calls { get; private set; }
        public string? LastToken { get; private set; }
        public string? LastRemoteIp { get; private set; }

        public Task<bool> VerifyAsync(string token, string? remoteIp, CancellationToken ct)
        {
            Calls++;
            LastToken = token;
            LastRemoteIp = remoteIp;
            if (Throw is not null) throw Throw;
            return Task.FromResult(Result);
        }
    }

    // ── MVC resource filter ────────────────────────────────────────────────

    private sealed class ActionProbe
    {
        public bool Ran { get; private set; }

        public Task<ResourceExecutedContext> Next(ResourceExecutingContext context)
        {
            Ran = true;
            return Task.FromResult(new ResourceExecutedContext(context, context.Filters));
        }
    }

    private static ResourceExecutingContext BuildResourceContext(
        FakeVerifier verifier,
        string? token,
        IPAddress? remoteIp = null)
    {
        var services = new ServiceCollection()
            .AddSingleton<ICloudflareTurnstileVerifier>(verifier)
            .BuildServiceProvider();
        var httpContext = new DefaultHttpContext { RequestServices = services };
        httpContext.Connection.RemoteIpAddress = remoteIp;
        if (token is not null)
            httpContext.Request.Headers[TurnstileCheck.HeaderName] = token;

        var actionContext = new ActionContext(httpContext, new RouteData(), new ActionDescriptor());
        return new ResourceExecutingContext(actionContext, new List<IFilterMetadata>(), new List<IValueProviderFactory>());
    }

    private static async Task<(ResourceExecutingContext Context, ActionProbe Probe)> RunFilter(
        FakeVerifier verifier,
        string? token,
        IPAddress? remoteIp = null)
    {
        var context = BuildResourceContext(verifier, token, remoteIp);
        var probe = new ActionProbe();
        await new RequireTurnstileAttribute().OnResourceExecutionAsync(context, () => probe.Next(context));
        return (context, probe);
    }

    private static void AssertCaptchaFailed(IActionResult? result)
    {
        var json = Assert.IsType<JsonResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, json.StatusCode);
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(json.Value));
        Assert.Equal("CaptchaFailed", doc.RootElement.GetProperty("code").GetString());
        Assert.Equal(
            "The system couldn't verify you as human. Please try again.",
            doc.RootElement.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Resource_MissingHeader_Returns400_AndSkipsVerifierAndAction()
    {
        var verifier = new FakeVerifier { Result = true };

        var (context, probe) = await RunFilter(verifier, null);

        AssertCaptchaFailed(context.Result);
        Assert.False(probe.Ran);
        Assert.Equal(0, verifier.Calls);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Resource_BlankHeader_Returns400_AndSkipsVerifierAndAction(string token)
    {
        var verifier = new FakeVerifier { Result = true };

        var (context, probe) = await RunFilter(verifier, token);

        AssertCaptchaFailed(context.Result);
        Assert.False(probe.Ran);
        Assert.Equal(0, verifier.Calls);
    }

    [Fact]
    public async Task Resource_TokenOver2048Chars_Returns400_AndSkipsVerifierAndAction()
    {
        var verifier = new FakeVerifier { Result = true };

        var (context, probe) = await RunFilter(verifier, new string('a', TurnstileCheck.MaxTokenLength + 1));

        AssertCaptchaFailed(context.Result);
        Assert.False(probe.Ran);
        Assert.Equal(0, verifier.Calls);
    }

    [Fact]
    public async Task Resource_RejectedToken_Returns400_AndDoesNotRunAction()
    {
        var verifier = new FakeVerifier { Result = false };

        var (context, probe) = await RunFilter(verifier, "bad-token");

        AssertCaptchaFailed(context.Result);
        Assert.False(probe.Ran);
        Assert.Equal(1, verifier.Calls);
    }

    [Theory]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(TaskCanceledException))]
    public async Task Resource_VerifierNetworkErrorOrTimeout_Returns400_AndDoesNotRunAction(Type exceptionType)
    {
        var verifier = new FakeVerifier { Throw = (Exception)Activator.CreateInstance(exceptionType)! };

        var (context, probe) = await RunFilter(verifier, "token");

        AssertCaptchaFailed(context.Result);
        Assert.False(probe.Ran);
    }

    [Fact]
    public async Task Resource_PassedToken_RunsAction_WithTokenAndRemoteIp()
    {
        var verifier = new FakeVerifier { Result = true };

        var (context, probe) = await RunFilter(verifier, "good-token", IPAddress.Parse("203.0.113.7"));

        Assert.True(probe.Ran);
        Assert.Null(context.Result);
        Assert.Equal("good-token", verifier.LastToken);
        Assert.Equal("203.0.113.7", verifier.LastRemoteIp);
    }

    [Fact]
    public void RequireTurnstile_IsAResourceFilter_SoItRunsBeforeModelBinding()
    {
        Assert.True(typeof(IAsyncResourceFilter).IsAssignableFrom(typeof(RequireTurnstileAttribute)));
        Assert.False(typeof(IActionFilter).IsAssignableFrom(typeof(RequireTurnstileAttribute)));
        Assert.False(typeof(IAsyncActionFilter).IsAssignableFrom(typeof(RequireTurnstileAttribute)));
    }

    [Theory]
    // Bot check once, at the first step. Later steps rely on the signup pass, the OTP
    // limits and the single-use "verified" grant instead.
    [InlineData(nameof(SignupController.VerifyTin), true)]
    [InlineData(nameof(SignupController.Register), false)]
    [InlineData(nameof(SignupController.SetPassword), false)]
    [InlineData(nameof(SignupController.VerifyOtp), false)]
    public void SignupActions_HaveTurnstileOnlyWhereExpected(string actionName, bool expected)
    {
        var method = typeof(SignupController).GetMethod(actionName, BindingFlags.Public | BindingFlags.Instance);
        Assert.NotNull(method);
        Assert.Equal(expected, method!.GetCustomAttribute<RequireTurnstileAttribute>() is not null);
        Assert.Null(typeof(SignupController).GetCustomAttribute<RequireTurnstileAttribute>());
    }

    // ── Minimal API wiring (real MapAuthEndpoints, fake services) ─────────

    private sealed class RecordingPasswordResetService : IPasswordResetService
    {
        public int Calls { get; private set; }

        public Task<SendOtpResult> SendOtpAsync(string userName, CancellationToken ct = default)
        { Calls++; return Task.FromResult<SendOtpResult>(new SendOtpResult.Sent()); }

        public Task<VerifyOtpResult> VerifyOtpAsync(string userName, string otp, CancellationToken ct = default)
        { Calls++; return Task.FromResult<VerifyOtpResult>(new VerifyOtpResult.Invalid()); }

        public Task<ResetPasswordResult> ResetPasswordAsync(string userName, string otp, string newPassword, CancellationToken ct = default)
        { Calls++; return Task.FromResult<ResetPasswordResult>(new ResetPasswordResult.InvalidOtp()); }
    }

    private sealed class RecordingMasterActivationService : IMasterActivationService
    {
        public int Calls { get; private set; }

        public Task<CompleteProfileResult> CompleteProfileAsync(string activationToken, CompleteProfileRequest request, CancellationToken ct = default)
        { Calls++; return Task.FromResult<CompleteProfileResult>(new CompleteProfileResult.InvalidToken()); }

        public Task<SetActivationPasswordResult> SetPasswordAsync(string activationToken, string newPassword, CancellationToken ct = default)
        { Calls++; return Task.FromResult<SetActivationPasswordResult>(new SetActivationPasswordResult.InvalidToken()); }
    }

    private sealed class RecordingLoginService : ILoginService
    {
        public int Calls { get; private set; }

        public Task<LoginResult> LoginAsync(string userName, string password, CancellationToken ct = default)
        { Calls++; return Task.FromResult<LoginResult>(new LoginResult.InvalidCredentials()); }
    }

    private sealed record AuthApp(
        WebApplication App,
        RecordingPasswordResetService Reset,
        RecordingMasterActivationService Activation,
        RecordingLoginService Login);

    private static AuthApp BuildAuthApp(FakeVerifier verifier)
    {
        var reset = new RecordingPasswordResetService();
        var activation = new RecordingMasterActivationService();
        var login = new RecordingLoginService();

        var builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton<ICloudflareTurnstileVerifier>(verifier);
        builder.Services.AddSingleton<IPasswordResetService>(reset);
        builder.Services.AddSingleton<IMasterActivationService>(activation);
        builder.Services.AddSingleton<ILoginService>(login);
        builder.Services.AddSingleton<ILoginOtpService>(_ => throw new InvalidOperationException("not used"));
        // Registered only so parameter inference treats them as services; /me and /logout are never invoked.
        builder.Services.AddSingleton<IProfileImageStorage>(_ => throw new InvalidOperationException("not used"));
        builder.Services.AddDbContext<CdnsDbContext>(o => o.UseInMemoryDatabase($"turnstile-{Guid.NewGuid()}"));

        var app = builder.Build();
        app.MapAuthEndpoints();
        return new AuthApp(app, reset, activation, login);
    }

    private static RouteEndpoint FindPost(WebApplication app, string path) =>
        ((IEndpointRouteBuilder)app).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Single(e =>
                string.Equals("/" + e.RoutePattern.RawText?.TrimStart('/'), path, StringComparison.OrdinalIgnoreCase)
                && (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.Contains("POST") ?? false));

    private sealed class HasBody : IHttpRequestBodyDetectionFeature
    {
        public bool CanHaveBody => true;
    }

    private static async Task<(int Status, string Body)> Invoke(
        WebApplication app,
        string path,
        string jsonBody,
        string? token)
    {
        using var scope = app.Services.CreateScope();
        var httpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        httpContext.Request.Method = "POST";
        httpContext.Request.Path = path;
        httpContext.Request.ContentType = "application/json";
        var bytes = Encoding.UTF8.GetBytes(jsonBody);
        httpContext.Request.Body = new MemoryStream(bytes);
        httpContext.Request.ContentLength = bytes.Length;
        // DefaultHttpContext reports "no body" unless told otherwise, which would fail binding.
        httpContext.Features.Set<IHttpRequestBodyDetectionFeature>(new HasBody());
        if (token is not null)
            httpContext.Request.Headers[TurnstileCheck.HeaderName] = token;
        var responseBody = new MemoryStream();
        httpContext.Response.Body = responseBody;

        await FindPost(app, path).RequestDelegate!(httpContext);

        return (httpContext.Response.StatusCode, Encoding.UTF8.GetString(responseBody.ToArray()));
    }

    public static TheoryData<string, string> ProtectedMinimalEndpoints => new()
    {
        { "/api/auth/password-reset/forgot-password", """{"userName":"someone@example.com"}""" },
        { "/api/auth/login", """{"userName":"someone@example.com","password":"x"}""" },
    };

    // Later steps: no widget, protected by OTP limits or the activation ticket instead.
    public static TheoryData<string, string> UnprotectedMinimalEndpoints => new()
    {
        { "/api/auth/password-reset/verify-otp", """{"userName":"someone@example.com","otp":"123456"}""" },
        { "/api/auth/password-reset/reset-password", """{"userName":"someone@example.com","otp":"123456","newPassword":"Passw0rd!"}""" },
        { "/api/auth/master-activation/profile", """{"activationToken":"some-ticket","firstName":"A","lastName":"B","mobile":"0771234567","nic":"200012345678","designation":"C"}""" },
        { "/api/auth/master-activation/password", """{"activationToken":"some-ticket","password":"Passw0rd!"}""" },
    };

    [Theory]
    [MemberData(nameof(UnprotectedMinimalEndpoints))]
    public async Task LaterStep_WithoutToken_ReachesService_AndNeverCallsVerifier(string path, string body)
    {
        var verifier = new FakeVerifier { Result = false };
        var auth = BuildAuthApp(verifier);

        var (_, responseBody) = await Invoke(auth.App, path, body, token: null);

        Assert.DoesNotContain("CaptchaFailed", responseBody);
        Assert.Equal(1, auth.Reset.Calls + auth.Activation.Calls + auth.Login.Calls);
        Assert.Equal(0, verifier.Calls);
    }

    [Theory]
    [MemberData(nameof(ProtectedMinimalEndpoints))]
    public async Task MinimalEndpoint_WithoutToken_Returns400CaptchaFailed_AndNeverCallsService(string path, string body)
    {
        var verifier = new FakeVerifier { Result = true };
        var auth = BuildAuthApp(verifier);

        var (status, responseBody) = await Invoke(auth.App, path, body, token: null);

        Assert.Equal(StatusCodes.Status400BadRequest, status);
        using var doc = JsonDocument.Parse(responseBody);
        Assert.Equal("CaptchaFailed", doc.RootElement.GetProperty("code").GetString());
        Assert.Equal(0, auth.Reset.Calls);
        Assert.Equal(0, auth.Activation.Calls);
        Assert.Equal(0, auth.Login.Calls);
        Assert.Equal(0, verifier.Calls);
    }

    [Theory]
    [MemberData(nameof(ProtectedMinimalEndpoints))]
    public async Task MinimalEndpoint_WithRejectedToken_Returns400CaptchaFailed_AndNeverCallsService(string path, string body)
    {
        var verifier = new FakeVerifier { Result = false };
        var auth = BuildAuthApp(verifier);

        var (status, responseBody) = await Invoke(auth.App, path, body, token: "bad-token");

        Assert.Equal(StatusCodes.Status400BadRequest, status);
        using var doc = JsonDocument.Parse(responseBody);
        Assert.Equal("CaptchaFailed", doc.RootElement.GetProperty("code").GetString());
        Assert.Equal(1, verifier.Calls);
        Assert.Equal(0, auth.Reset.Calls + auth.Activation.Calls + auth.Login.Calls);
    }

    [Theory]
    [MemberData(nameof(ProtectedMinimalEndpoints))]
    public async Task MinimalEndpoint_WithPassedToken_ReachesService(string path, string body)
    {
        var verifier = new FakeVerifier { Result = true };
        var auth = BuildAuthApp(verifier);

        var (_, responseBody) = await Invoke(auth.App, path, body, token: "good-token");

        Assert.DoesNotContain("CaptchaFailed", responseBody);
        Assert.Equal(1, auth.Reset.Calls + auth.Activation.Calls + auth.Login.Calls);
    }
}
