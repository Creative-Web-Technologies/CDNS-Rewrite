using System.Net;
using System.Text.Json;
using Cdns.Api.Endpoints.Auth;
using Cdns.Application.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;

namespace Cdns.Infrastructure.Tests;

/// <summary>
/// Unit tests for <see cref="TurnstileEndpointFilter"/> on POST /api/auth/login.
/// A rejected check must return 400 CaptchaFailed and never run the login handler.
/// </summary>
public class TurnstileEndpointFilterTests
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

    private sealed class HandlerProbe
    {
        public bool Ran { get; private set; }
        public static readonly object HandlerResult = new();

        public ValueTask<object?> Next(EndpointFilterInvocationContext _)
        {
            Ran = true;
            return ValueTask.FromResult<object?>(HandlerResult);
        }
    }

    private static EndpointFilterInvocationContext BuildContext(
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
            httpContext.Request.Headers[TurnstileEndpointFilter.HeaderName] = token;
        return new DefaultEndpointFilterInvocationContext(httpContext);
    }

    private static void AssertCaptchaFailed(object? result)
    {
        var statusResult = Assert.IsAssignableFrom<IStatusCodeHttpResult>(result);
        Assert.Equal(StatusCodes.Status400BadRequest, statusResult.StatusCode);

        var valueResult = Assert.IsAssignableFrom<IValueHttpResult>(result);
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(valueResult.Value));
        Assert.Equal("CaptchaFailed", json.RootElement.GetProperty("code").GetString());
        Assert.Equal(
            "The system couldn't verify you as human. Please try again.",
            json.RootElement.GetProperty("message").GetString());
    }

    [Fact]
    public async Task MissingHeader_Returns400_AndSkipsVerifierAndHandler()
    {
        var verifier = new FakeVerifier { Result = true };
        var probe = new HandlerProbe();

        var result = await new TurnstileEndpointFilter().InvokeAsync(BuildContext(verifier, null), probe.Next);

        AssertCaptchaFailed(result);
        Assert.False(probe.Ran);
        Assert.Equal(0, verifier.Calls);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task BlankHeader_Returns400_AndSkipsVerifierAndHandler(string token)
    {
        var verifier = new FakeVerifier { Result = true };
        var probe = new HandlerProbe();

        var result = await new TurnstileEndpointFilter().InvokeAsync(BuildContext(verifier, token), probe.Next);

        AssertCaptchaFailed(result);
        Assert.False(probe.Ran);
        Assert.Equal(0, verifier.Calls);
    }

    [Fact]
    public async Task TokenOver2048Chars_Returns400_AndSkipsVerifierAndHandler()
    {
        var verifier = new FakeVerifier { Result = true };
        var probe = new HandlerProbe();
        var token = new string('a', TurnstileEndpointFilter.MaxTokenLength + 1);

        var result = await new TurnstileEndpointFilter().InvokeAsync(BuildContext(verifier, token), probe.Next);

        AssertCaptchaFailed(result);
        Assert.False(probe.Ran);
        Assert.Equal(0, verifier.Calls);
    }

    [Fact]
    public async Task RejectedToken_Returns400_AndDoesNotRunHandler()
    {
        var verifier = new FakeVerifier { Result = false };
        var probe = new HandlerProbe();

        var result = await new TurnstileEndpointFilter().InvokeAsync(BuildContext(verifier, "bad-token"), probe.Next);

        AssertCaptchaFailed(result);
        Assert.False(probe.Ran);
        Assert.Equal(1, verifier.Calls);
    }

    [Theory]
    [InlineData(typeof(HttpRequestException))]
    [InlineData(typeof(TaskCanceledException))]
    public async Task VerifierNetworkErrorOrTimeout_Returns400_AndDoesNotRunHandler(Type exceptionType)
    {
        var verifier = new FakeVerifier { Throw = (Exception)Activator.CreateInstance(exceptionType)! };
        var probe = new HandlerProbe();

        var result = await new TurnstileEndpointFilter().InvokeAsync(BuildContext(verifier, "token"), probe.Next);

        AssertCaptchaFailed(result);
        Assert.False(probe.Ran);
    }

    [Fact]
    public async Task PassedToken_RunsHandler_WithTokenAndRemoteIp()
    {
        var verifier = new FakeVerifier { Result = true };
        var probe = new HandlerProbe();
        var context = BuildContext(verifier, "good-token", IPAddress.Parse("203.0.113.7"));

        var result = await new TurnstileEndpointFilter().InvokeAsync(context, probe.Next);

        Assert.True(probe.Ran);
        Assert.Same(HandlerProbe.HandlerResult, result);
        Assert.Equal("good-token", verifier.LastToken);
        Assert.Equal("203.0.113.7", verifier.LastRemoteIp);
    }

    [Fact]
    public async Task UnknownRemoteIp_PassesNull_NotUnknown()
    {
        var verifier = new FakeVerifier { Result = true };
        var probe = new HandlerProbe();

        await new TurnstileEndpointFilter().InvokeAsync(BuildContext(verifier, "good-token"), probe.Next);

        Assert.True(probe.Ran);
        Assert.Null(verifier.LastRemoteIp);
    }
}
