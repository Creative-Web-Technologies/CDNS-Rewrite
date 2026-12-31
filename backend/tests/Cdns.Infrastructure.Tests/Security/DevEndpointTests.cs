using System.Diagnostics;
using System.Net;
using Cdns.Api.Endpoints.Dev;
using Cdns.Infrastructure.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Cdns.Infrastructure.Tests.Security;

/// <summary>
/// The /api/dev endpoints exist only in Development. This starts the API's own Program, so it
/// proves what is really mapped and not a copy of the setup.
/// </summary>
[Collection(ClaimPostgresCollection.Name)]
public class DevEndpointTests
{
    private const string AutoComplete = "/api/dev/cusdecs/auto-complete";

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("Test")]
    public async Task Outside_Development_the_real_API_has_no_dev_endpoint(string environment)
    {
        // Nothing connects to a database at start-up outside Development.
        await using var api = await RealApi.StartAsync(environment, "Host=placeholder;Database=placeholder");

        Assert.Equal(HttpStatusCode.OK, await api.SendAsync(HttpMethod.Get, "/health"));
        Assert.Contains(api.Routes, r => r.Contains("auto-complete")); // the setting is there, so the list is real
        Assert.DoesNotContain(api.Routes, r => r.Contains("api/dev", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(HttpStatusCode.NotFound, await api.SendAsync(HttpMethod.Post, AutoComplete));
    }

    [ClaimPostgresFact]
    public async Task In_Development_the_real_API_has_it_for_signed_in_members_and_Masters()
    {
        await using (ClaimPgDatabase.OpenFresh(ClaimPgDatabase.ConnectionString())) { }
        await using var api = await RealApi.StartAsync("Development", ClaimPgDatabase.ConnectionString());

        var endpoint = Assert.Single(api.Endpoints, e => e.RoutePattern.RawText == AutoComplete);
        Assert.Equal("MemberOrMaster", endpoint.Metadata.GetMetadata<IAuthorizeData>()!.Policy);
        Assert.Equal(HttpStatusCode.Unauthorized, await api.SendAsync(HttpMethod.Post, AutoComplete));
    }

    /// <summary>The settings button and the dev endpoint over HTTP, as two signed-in members.</summary>
    [ClaimPostgresFact]
    public async Task Settings_and_dev_run_act_for_the_signed_in_member_only()
    {
        var w = new AutoCompleteWorld { Clock = new Cdns.Infrastructure.Services.ColomboBusinessClock() };
        var (ann, ben) = (SecretToken.New(), SecretToken.New());
        await w.ChangeAsync(async db =>
        {
            // The start-up seed skips a database that already has this TIN. Without it, the seed's generated
            // ids clash with the fixed ids used here, unless earlier tests have moved the id counters on.
            ClaimSeed.Company(db, 3, "Already seeded", "100000001");
            foreach (var s in await db.MemberSubscriptions.ToListAsync())
            {
                s.ExpiryDate = w.Clock.StartOfToday().AddDays(30);
                s.Key = w.Keys.Generate(s);
            }
            db.MemberLoginSessions.AddRange(
                new() { MemberId = AutoCompleteWorld.Ann, SessionIdHash = SecretToken.Hash(ann)!, UserName = "Ann@t", LoginDateTime = DateTimeOffset.UtcNow },
                new() { MemberId = AutoCompleteWorld.Ben, SessionIdHash = SecretToken.Hash(ben)!, UserName = "Ben@t", LoginDateTime = DateTimeOffset.UtcNow });
        });
        await w.AddAsync(1, declarant: AutoCompleteWorld.Ann, consignee: AutoCompleteWorld.Ben);

        await using var api = await RealApi.StartAsync("Development", ClaimPgDatabase.ConnectionString());
        const string setting = "/api/member/profile/auto-complete";

        Assert.Contains("\"autoCompleteEnabled\":false", await api.TextAsync(HttpMethod.Get, "/api/member/profile", ann));
        Assert.Equal("""{"autoCompleteEnabled":true}""", await api.TextAsync(HttpMethod.Put, setting, ann, """{"enabled":true}"""));
        Assert.Equal("""{"autoCompleteEnabled":true}""", await api.TextAsync(HttpMethod.Put, setting, ben, """{"enabled":true}"""));
        Assert.Equal("""{"code":"InvalidRequest"}""", await api.TextAsync(HttpMethod.Put, setting, ann, "{}"));
        Assert.Contains("\"autoCompleteEnabled\":true", await api.TextAsync(HttpMethod.Get, "/api/company/profile", ann));

        await w.StatusAsync(1);
        Assert.Equal("""{"completed":1,"failed":0}""", await api.TextAsync(HttpMethod.Post, AutoComplete, ann));

        var c = await w.ReadAsync(1);
        Assert.Equal((AutoCompleteWorld.Ann, null), (c.DeclarantCompletedById!.Value, c.ConsigneeCompletedById)); // not Ben's
    }

    /// <summary>
    /// Runs the entry point of Cdns.Api on a free loopback port. The content root is an empty
    /// folder, so no local appsettings file is read. .NET announces every host it builds; the
    /// marker setting picks out this one. The folder has no wwwroot unless pageFiles are given.
    /// </summary>
    internal sealed class RealApi : IAsyncDisposable, IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>
    {
        private readonly string _marker = Guid.NewGuid().ToString("N");
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("cdns-api-test-");
        private readonly TaskCompletionSource<IHost> _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly List<IDisposable> _subscriptions = [];
        private readonly HttpClient _client = new();
        private Task _run = Task.CompletedTask;
        private IHost _host = null!;

        public List<RouteEndpoint> Endpoints { get; private set; } = [];
        public IEnumerable<string> Routes => Endpoints.Select(e => e.RoutePattern.RawText ?? "");

        public static async Task<RealApi> StartAsync(
            string environment, string connection, params (string Path, string Text)[] pageFiles)
        {
            var api = new RealApi();
            foreach (var (path, text) in pageFiles)
            {
                var file = new FileInfo(Path.Combine(api._root.FullName, "wwwroot", path));
                file.Directory!.Create();
                await File.WriteAllTextAsync(file.FullName, text);
            }
            api._subscriptions.Add(DiagnosticListener.AllListeners.Subscribe(api));
            string[] args =
            [
                $"--environment={environment}", "--applicationName=Cdns.Api", $"--contentRoot={api._root.FullName}", $"--TestMarker={api._marker}",
                "--urls=http://127.0.0.1:0", $"--ConnectionStrings:Default={connection}",
                "--Cdns:MemberSubscriptionSecret=test-secret", "--Jwt:Secret=test-only-secret-of-more-than-32-characters",
                "--Jwt:Issuer=CDNS", "--Jwt:Audience=CDNS", "--Jwt:ExpiryMinutes=60", "--Smtp:Enabled=false",
                $"--Cdns:Storage:ProfileImagesPath={Path.Combine(api._root.FullName, "images")}",
            ];
            var main = typeof(DevEndpoints).Assembly.EntryPoint!;
            api._run = Task.Factory.StartNew(() => { main.Invoke(null, [args]); }, TaskCreationOptions.LongRunning);

            var first = await Task.WhenAny(api._started.Task, api._run, Task.Delay(TimeSpan.FromSeconds(60)));
            if (first == api._run) await api._run; // it stopped: show why
            Assert.True(first == api._started.Task, "The API did not start.");

            api._host = await api._started.Task;
            api._client.BaseAddress = new Uri(api._host.Services.GetRequiredService<IServer>()
                .Features.Get<IServerAddressesFeature>()!.Addresses.First());
            api.Endpoints = api._host.Services.GetRequiredService<EndpointDataSource>().Endpoints
                .OfType<RouteEndpoint>().ToList();
            return api;
        }

        public async Task<HttpStatusCode> SendAsync(HttpMethod method, string path, string? session = null)
        {
            var request = new HttpRequestMessage(method, path);
            if (session is not null) request.Headers.Add("Cookie", $"session_id={session}");
            using var response = await _client.SendAsync(request);
            return response.StatusCode;
        }

        public Task<HttpResponseMessage> GetAsync(string path) => _client.GetAsync(path);

        public async Task<string> TextAsync(HttpMethod method, string path, string session, string? json = null)
        {
            var request = new HttpRequestMessage(method, path);
            request.Headers.Add("Cookie", $"session_id={session}");
            if (json is not null) request.Content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
            using var response = await _client.SendAsync(request);
            return await response.Content.ReadAsStringAsync();
        }

        void IObserver<DiagnosticListener>.OnNext(DiagnosticListener listener)
        {
            if (listener.Name == "Microsoft.Extensions.Hosting") _subscriptions.Add(listener.Subscribe(this));
        }

        void IObserver<KeyValuePair<string, object?>>.OnNext(KeyValuePair<string, object?> e)
        {
            if (e.Key != "HostBuilt" || e.Value is not IHost host) return;
            if (host.Services.GetRequiredService<IConfiguration>()["TestMarker"] != _marker) return;
            host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStarted
                .Register(() => _started.TrySetResult(host));
        }

        void IObserver<DiagnosticListener>.OnCompleted() { }
        void IObserver<DiagnosticListener>.OnError(Exception error) { }
        void IObserver<KeyValuePair<string, object?>>.OnCompleted() { }
        void IObserver<KeyValuePair<string, object?>>.OnError(Exception error) { }

        public async ValueTask DisposeAsync()
        {
            _client.Dispose();
            _host?.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();
            await Task.WhenAny(_run, Task.Delay(TimeSpan.FromSeconds(20)));
            foreach (var s in _subscriptions) s.Dispose();
            _root.Delete(recursive: true);
        }
    }
}
