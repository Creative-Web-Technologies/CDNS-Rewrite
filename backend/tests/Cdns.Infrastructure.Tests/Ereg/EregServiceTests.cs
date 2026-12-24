using System.Net;
using System.Text;
using System.Text.Json;
using Cdns.Application.Interfaces;
using Cdns.Infrastructure.ExternalServices;
using Cdns.Infrastructure.Tests.Email;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Cdns.Infrastructure.Tests.Ereg;

/// <summary>The real eReg call, over a fake HTTP handler. The real eReg is never contacted.</summary>
public class EregServiceTests
{
    private const string VectorSignature = "1c30a3920d79e3ca2938f6b81d8743d27e40d5ecc6851b18a76a578a2763e720";

    private static EregService Service(FakeEregHandler handler, ListLogger<EregService>? log = null, TimeSpan? timeout = null) =>
        new(new HttpClient(handler) { Timeout = timeout ?? EregSetup.Timeout }, EregConfig.Real(), log ?? new());

    private static async Task<string> SentBodyAsync(string username, string password)
    {
        var handler = FakeEregHandler.Answering(HttpStatusCode.OK, "true");
        await Service(handler).ValidateMasterActivation(username, password);
        return Encoding.UTF8.GetString(handler.Body);
    }

    // ── Request ───────────────────────────────────────────────────────────────

    [Fact]
    public async Task Request_MatchesTheLegacyTestVector()
    {
        var handler = FakeEregHandler.Answering(HttpStatusCode.OK, "true");

        await Service(handler).ValidateMasterActivation("testuser", "testpass");

        Assert.Equal(61, handler.Body.Length);
        Assert.Equal(
            "{\r\n    \"username\": \"testuser\",\r\n    \"password\": \"testpass\"\r\n}",
            Encoding.UTF8.GetString(handler.Body));
        Assert.Equal(VectorSignature, handler.Signature);
        Assert.Equal(HttpMethod.Post, handler.Method);
        Assert.Equal(EregConfig.Url, handler.Url!.ToString());
        Assert.Equal("application/json; charset=utf-8", handler.ContentType);
    }

    [Theory]
    [InlineData("pässwörd-සිංහල-😀")]
    [InlineData("a<b>&c'd+e/f=g`h")]
    [InlineData("  spaces kept  ")]
    [InlineData("\u007f\u0085\u2028")] // JSON allows these unescaped, so they stay as legacy sent them
    public async Task Request_ValuesJsonAllows_AreSentExactlyAsLegacySentThem(string password)
    {
        Assert.Equal(
            "{\r\n    \"username\": \"user@x.lk\",\r\n    \"password\": \"" + password + "\"\r\n}",
            await SentBodyAsync("user@x.lk", password));
    }

    [Fact]
    public async Task Request_QuotesBackslashesAndControlCharacters_AreEscaped()
    {
        var body = await SentBodyAsync("a\"b", "c\\d\r\n\t\0\u001f");

        Assert.Equal(
            "{\r\n    \"username\": \"a\\\"b\",\r\n    \"password\": \"c\\\\d\\u000d\\u000a\\u0009\\u0000\\u001f\"\r\n}", body);
    }

    [Fact]
    public async Task Request_APasswordCannotAddItsOwnFields()
    {
        const string password = "x\", \"username\": \"someone-else";

        using var json = JsonDocument.Parse(await SentBodyAsync("me", password));

        Assert.Equal(2, json.RootElement.EnumerateObject().Count());
        Assert.Equal("me", json.RootElement.GetProperty("username").GetString());
        Assert.Equal(password, json.RootElement.GetProperty("password").GetString());
    }

    [Fact]
    public void Signature_CoversTheUtf8Bytes_OfBodyAndSecret()
    {
        // Independent of the code under test: printf 'é' | openssl dgst -sha256 -hmac 'ключ'
        Assert.Equal(SignedElsewhere, EregService.Sign(Encoding.UTF8.GetBytes("é"), "ключ"));
    }

    private const string SignedElsewhere = "e4c4aaaf72dd2e06b6b8cd1791be87d4afbfc84dd6b4bf44da66a7ec5a0c2a6e";

    // ── Response ──────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData(" true\r\n", true)]
    [InlineData("\nfalse ", false)]
    public async Task Answer_TrueIsAccepted_FalseIsAWrongPassword(string body, bool expected)
    {
        var handler = FakeEregHandler.Answering(HttpStatusCode.OK, body);

        Assert.Equal(expected, await Service(handler).ValidateMasterActivation("u", "p"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("True")]
    [InlineData("\"true\"")]
    [InlineData("1")]
    [InlineData("null")]
    [InlineData("true true")]
    [InlineData("{\"result\":true}")]
    [InlineData("<html>maintenance</html>")]
    public async Task Answer_AnyOtherBody_IsUnavailable(string body)
    {
        var handler = FakeEregHandler.Answering(HttpStatusCode.OK, body);

        await Assert.ThrowsAsync<EregUnavailableException>(() => Service(handler).ValidateMasterActivation("u", "p"));
        Assert.Equal(1, handler.Calls);
    }

    [Theory]
    [InlineData(302)]
    [InlineData(400)]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(429)]
    [InlineData(500)]
    [InlineData(503)]
    public async Task Answer_NonSuccessStatus_IsUnavailable_EvenWhenTheBodySaysTrueOrFalse(int status)
    {
        foreach (var body in new[] { "true", "false" })
        {
            var handler = FakeEregHandler.Answering((HttpStatusCode)status, body);
            var log = new ListLogger<EregService>();

            await Assert.ThrowsAsync<EregUnavailableException>(() => Service(handler, log).ValidateMasterActivation("u", "p"));

            Assert.Equal(1, handler.Calls); // no retry
            Assert.Contains(status.ToString(), Assert.Single(log.Lines).Text);
        }
    }

    [Fact]
    public async Task Timeout_IsUnavailable_AndNotRetried()
    {
        var handler = new FakeEregHandler(() => new HttpResponseMessage()) { HangUntilCancelled = true };

        await Assert.ThrowsAsync<EregUnavailableException>(() =>
            Service(handler, timeout: TimeSpan.FromMilliseconds(50)).ValidateMasterActivation("u", "p"));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task NetworkError_IsUnavailable_AndNotRetried()
    {
        var handler = new FakeEregHandler(() => throw new HttpRequestException("connection refused"));

        await Assert.ThrowsAsync<EregUnavailableException>(() => Service(handler).ValidateMasterActivation("u", "p"));
        Assert.Equal(1, handler.Calls);
    }

    // ── Logs ──────────────────────────────────────────────────────────────────

    /// <summary>Every log line of every category at every level, including the HTTP client's own.</summary>
    internal sealed class CapturingProvider : ILoggerProvider
    {
        private readonly ListLogger<object> _log = new();
        public string All => _log.All;
        public string Categories { get; private set; } = string.Empty;
        public ILogger CreateLogger(string categoryName)
        {
            Categories += categoryName + "\n";
            return _log;
        }

        public void Dispose() { }
    }

    [Theory]
    [InlineData(200, "true")]
    [InlineData(200, "false")]
    [InlineData(200, "secret-answer")]
    [InlineData(500, "secret-answer")]
    [InlineData(0, "")] // network error
    public async Task Logs_NeverHoldTheCredentialsSecretSignatureOrABody_ThroughTheRegisteredClient(int status, string body)
    {
        var handler = status == 0
            ? new FakeEregHandler(() => throw new HttpRequestException("failed for the-user the-password"))
            : FakeEregHandler.Answering((HttpStatusCode)status, body);
        var logs = new CapturingProvider();
        await using var app = EregSetupTests.Services(Environments.Production, services =>
        {
            services.AddLogging(l => l.SetMinimumLevel(LogLevel.Trace).AddProvider(logs));
            services.AddHttpClient(nameof(IEregService)).ConfigurePrimaryHttpMessageHandler(() => handler);
        }, (EregSetup.ApiUrlKey, EregConfig.Url), (EregSetup.SecretKey, "the-secret"));
        await using var scope = app.CreateAsyncScope();

        try { await scope.ServiceProvider.GetRequiredService<IEregService>().ValidateMasterActivation("the-user", "the-password"); }
        catch (EregUnavailableException ex) { Assert.Null(ex.InnerException); }

        Assert.Equal(1, handler.Calls);
        foreach (var hidden in new[] { "the-user", "the-password", "the-secret", handler.Signature!, "secret-answer", "ereg.test", "EXCEPTION ATTACHED" })
            Assert.DoesNotContain(hidden, logs.All);
    }
}
