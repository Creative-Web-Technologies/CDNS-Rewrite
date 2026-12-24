using Cdns.Application.Interfaces;
using Cdns.Infrastructure.ExternalServices;
using Cdns.Infrastructure.Tests.Email;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Cdns.Infrastructure.Tests.Ereg;

/// <summary>Which eReg service runs in each environment, resolved from the registrations the API uses.</summary>
public class EregSetupTests
{
    private static readonly (string, string?) Url = (EregSetup.ApiUrlKey, EregConfig.Url);
    private static readonly (string, string?) Secret = (EregSetup.SecretKey, EregConfig.Secret);
    private static readonly (string, string?) FakePassword = (EregSetup.FakePasswordKey, "dev-only-password");

    internal static ServiceProvider Services(
        string environment, Action<IServiceCollection>? configure, params (string Key, string? Value)[] settings)
    {
        // Never connected to: nothing in these tests resolves the DbContext.
        var configuration = EregConfig.Build(
            [("ConnectionStrings:Default", "Host=localhost;Database=ereg_test_throwaway"), .. settings]);
        var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IConfiguration>(configuration)
            .AddInfrastructure(configuration, new TestEnvironment(environment));
        configure?.Invoke(services);
        return services.BuildServiceProvider(validateScopes: true);
    }

    private static async Task AssertRunsAsync<TService>(string environment, params (string Key, string? Value)[] settings)
    {
        await using var app = Services(environment, null, settings);
        await using var scope = app.CreateAsyncScope();
        Assert.IsType<TService>(scope.ServiceProvider.GetRequiredService<IEregService>());
    }

    /// <summary>The environment name .NET uses when ASPNETCORE_ENVIRONMENT is not set.</summary>
    private static string EnvironmentWhenNotSet() =>
        Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { DisableDefaults = true })
            .Environment.EnvironmentName;

    public static TheoryData<string> OutsideDevelopment => new()
    {
        Environments.Staging, Environments.Production, "Testing", // not set is the same as Production, see below
    };

    // ── Which service runs ────────────────────────────────────────────────────

    [Fact]
    public void NoEnvironmentSet_MeansProduction() => Assert.Equal(Environments.Production, EnvironmentWhenNotSet());

    [Fact]
    public async Task Development_RunsTheFake_EvenWhenTheRealSettingsArePresent()
    {
        await AssertRunsAsync<FakeEregService>(Environments.Development, FakePassword);
        await AssertRunsAsync<FakeEregService>(Environments.Development, FakePassword, Url, Secret);
    }

    [Theory]
    [MemberData(nameof(OutsideDevelopment))]
    public async Task OutsideDevelopment_RunsTheRealOne_WhenBothSettingsAreUsable(string environment)
    {
        await AssertRunsAsync<EregService>(environment, Url, Secret);
        Assert.Null(EregConfig.Setup(environment, Url, Secret).Warning);
    }

    [Theory]
    [MemberData(nameof(OutsideDevelopment))]
    public async Task OutsideDevelopment_RunsTheClosedOne_WhenASettingIsMissing(string environment)
    {
        await AssertRunsAsync<ClosedEregService>(environment);
        await AssertRunsAsync<ClosedEregService>(environment, Url);
        await AssertRunsAsync<ClosedEregService>(environment, Secret);
    }

    [Theory]
    [MemberData(nameof(OutsideDevelopment))]
    public async Task OutsideDevelopment_NothingTurnsTheFakeOn(string environment)
    {
        await AssertRunsAsync<ClosedEregService>(environment, ("Ereg:UseFake", "true"), FakePassword);
        await AssertRunsAsync<EregService>(environment, ("Ereg:UseFake", "true"), FakePassword, Url, Secret);
    }

    public static TheoryData<string?> NotRealValues => new()
    {
        null, "", "   ", "replace-with-the-ereg-signing-secret", "your_ereg_secret_here", "<secret>",
        "CHANGE_ME", "changeme", "a-placeholder-value",
    };

    [Theory]
    [MemberData(nameof(NotRealValues))]
    public void MissingOrPlaceholderSettings_AreNotUsed_AndTheWarningNamesTheKeyOnly(string? value)
    {
        foreach (var (key, other) in new[] { (EregSetup.ApiUrlKey, Secret), (EregSetup.SecretKey, Url) })
        {
            var setup = EregConfig.Setup(Environments.Production, (key, value), other);

            Assert.Equal(EregMode.Closed, setup.Mode);
            Assert.Contains(key, setup.Warning);
            Assert.DoesNotContain(other.Item1, setup.Warning);
            if (!string.IsNullOrWhiteSpace(value)) Assert.DoesNotContain(value, setup.Warning);
        }
    }

    [Theory]
    [InlineData("http://ereg.test/api")]
    [InlineData("ftp://ereg.test/api")]
    [InlineData("ereg.test/api")]
    [InlineData("/api")]
    [InlineData("https://your-ereg-host/api")]
    public void OutsideDevelopment_TheUrlMustBeARealHttpsAddress(string url)
    {
        var setup = EregConfig.Setup(Environments.Production, (EregSetup.ApiUrlKey, url), Secret);

        Assert.Equal(EregMode.Closed, setup.Mode);
        Assert.Contains(EregSetup.ApiUrlKey, setup.Warning);
        Assert.DoesNotContain(url, setup.Warning);
    }

    [Fact]
    public async Task ThePlaceholdersInTheCommittedExampleFile_AreRecognised()
    {
        var example = new ConfigurationBuilder().AddJsonFile(ExampleFile()).Build();
        var settings = new[] { EregSetup.ApiUrlKey, EregSetup.SecretKey, EregSetup.FakePasswordKey }
            .Select(key => (key, example[key])).ToArray();
        Assert.All(settings, s => Assert.False(string.IsNullOrWhiteSpace(s.Item2), $"{s.key} is not in the example file."));

        var production = EregConfig.Setup(Environments.Production, settings);
        Assert.Contains(EregSetup.ApiUrlKey, production.Warning);
        Assert.Contains(EregSetup.SecretKey, production.Warning);

        var development = EregConfig.Setup(Environments.Development, settings);
        await Assert.ThrowsAsync<EregUnavailableException>(() =>
            new FakeEregService(development).ValidateMasterActivation("u", example[EregSetup.FakePasswordKey]!));
    }

    private static string ExampleFile()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "src", "Cdns.Api", "appsettings.Development.example.json");
            if (File.Exists(path)) return path;
        }
        throw new FileNotFoundException("appsettings.Development.example.json was not found above the test folder.");
    }

    [Fact]
    public async Task TheRealClient_HasATenSecondTimeout()
    {
        await using var app = Services(Environments.Production, null, Url, Secret);

        var client = app.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(IEregService));

        Assert.Equal(TimeSpan.FromSeconds(10), client.Timeout);
    }

    // ── Startup warning ───────────────────────────────────────────────────────

    [Fact]
    public void StartupWarning_IsLoggedOnce_WhenEregIsNotConfigured_AndNotWhenItIs()
    {
        var log = new ListLogger<EregSetup>();

        EregConfig.Real().LogStartupWarning(log);
        EregConfig.Setup(Environments.Development, FakePassword).LogStartupWarning(log);
        Assert.Empty(log.Lines);

        EregConfig.Setup(Environments.Production).LogStartupWarning(log);
        var (level, text) = Assert.Single(log.Lines);
        Assert.Equal(LogLevel.Warning, level);
        Assert.Contains("eReg is not configured", text);
    }

    // ── Closed and fake services ──────────────────────────────────────────────

    [Fact]
    public async Task Closed_IsUnavailable_AndDoesNotLogTheCredentials()
    {
        var log = new ListLogger<ClosedEregService>();

        await Assert.ThrowsAsync<EregUnavailableException>(() =>
            new ClosedEregService(log).ValidateMasterActivation("the-user", "the-password"));

        Assert.DoesNotContain("the-user", log.All);
        Assert.DoesNotContain("the-password", log.All);
    }

    [Fact]
    public async Task Fake_AcceptsOnlyTheConfiguredPassword()
    {
        var fake = new FakeEregService(EregConfig.Setup(Environments.Development, FakePassword));

        Assert.True(await fake.ValidateMasterActivation("anyone", FakePassword.Item2!));
        Assert.False(await fake.ValidateMasterActivation("anyone", "wrong"));
    }

    [Theory]
    [MemberData(nameof(NotRealValues))]
    public async Task Fake_WithoutARealPassword_AcceptsNothing_AndWarnsAtStartup(string? configured)
    {
        var setup = EregConfig.Setup(Environments.Development, (EregSetup.FakePasswordKey, configured));
        var fake = new FakeEregService(setup);

        foreach (var typed in new[] { configured ?? "", "", "anything" })
            await Assert.ThrowsAsync<EregUnavailableException>(() => fake.ValidateMasterActivation("anyone", typed));
        Assert.Contains(EregSetup.FakePasswordKey, setup.Warning);
    }
}
