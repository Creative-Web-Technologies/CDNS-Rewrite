using System.Net;
using System.Text;
using Cdns.Infrastructure.ExternalServices;
using Cdns.Infrastructure.Tests.Email;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Cdns.Infrastructure.Tests.Ereg;

/// <summary>Stands in for eReg: records what would have been sent. Nothing leaves the process.</summary>
internal sealed class FakeEregHandler(Func<HttpResponseMessage> answer) : HttpMessageHandler
{
    public int Calls { get; private set; }
    public HttpMethod? Method { get; private set; }
    public Uri? Url { get; private set; }
    public byte[] Body { get; private set; } = [];
    public string? ContentType { get; private set; }
    public string? Signature { get; private set; }
    public bool HangUntilCancelled { get; init; }

    public static FakeEregHandler Answering(HttpStatusCode status, string body) =>
        new(() => new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Calls++;
        Method = request.Method;
        Url = request.RequestUri;
        Body = await request.Content!.ReadAsByteArrayAsync(ct);
        ContentType = request.Content.Headers.GetValues("Content-Type").Single();
        Signature = request.Headers.GetValues("SIGNATURE").Single();
        if (HangUntilCancelled) await Task.Delay(Timeout.Infinite, ct);
        return answer();
    }
}

internal static class EregConfig
{
    public const string Url = "https://ereg.test/api/validate";
    public const string Secret = "test-secret";

    public static IConfiguration Build(params (string Key, string? Value)[] settings) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(settings.ToDictionary(s => s.Key, s => s.Value))
            .Build();

    public static EregSetup Setup(string environment, params (string Key, string? Value)[] settings) =>
        EregSetup.From(Build(settings), new TestEnvironment(environment));

    public static EregSetup Real(string secret = Secret) =>
        Setup(Environments.Production, (EregSetup.ApiUrlKey, Url), (EregSetup.SecretKey, secret));
}
