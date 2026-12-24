using Cdns.Infrastructure.Email;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Cdns.Infrastructure.Tests.Email;

/// <summary>Binding, validation and startup behaviour of the "Smtp" section. No network, no database.</summary>
public class SmtpOptionsTests
{
    private static ValidateOptionsResult Validate(SmtpOptions o) => new SmtpOptionsValidator().Validate(null, o);

    private static SmtpOptions ValidEnabled() => new()
    {
        Enabled = true,
        Host = "smtp.example.test",
        Port = 25,
        FromAddress = "noreply@example.test"
    };

    // ── Validation ───────────────────────────────────────────────────────

    [Fact]
    public void Disabled_NothingRequired() =>
        Assert.True(Validate(new SmtpOptions { Enabled = false, Host = "", Port = 0, FromAddress = "" }).Succeeded);

    [Fact]
    public void Enabled_Valid_Succeeds() => Assert.True(Validate(ValidEnabled()).Succeeded);

    [Fact]
    public void Enabled_MissingHost_FailsNamingKey()
    {
        var o = ValidEnabled(); o.Host = " ";
        var result = Validate(o);
        Assert.True(result.Failed);
        Assert.Contains("Smtp:Host", result.FailureMessage);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(65536)]
    public void Enabled_PortOutOfRange_FailsNamingKey(int port)
    {
        var o = ValidEnabled(); o.Port = port;
        Assert.Contains("Smtp:Port", Validate(o).FailureMessage);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(65535)]
    public void Enabled_PortAtLimits_Succeeds(int port)
    {
        var o = ValidEnabled(); o.Port = port;
        Assert.True(Validate(o).Succeeded);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-address")]
    [InlineData("CDNS <noreply@example.test>")]
    public void Enabled_BadFromAddress_FailsNamingKey(string from)
    {
        var o = ValidEnabled(); o.FromAddress = from;
        Assert.Contains("Smtp:FromAddress", Validate(o).FailureMessage);
    }

    [Fact]
    public void Enabled_PasswordWithoutUsername_Allowed()
    {
        var o = ValidEnabled(); o.Password = "x";
        Assert.True(Validate(o).Succeeded);
    }

    // ── Binding ──────────────────────────────────────────────────────────

    private static SmtpOptions Bind(IConfiguration configuration)
    {
        var services = new ServiceCollection();
        services.AddOptions<SmtpOptions>().Bind(configuration.GetSection(SmtpOptions.SectionName));
        using var provider = services.BuildServiceProvider();
        return provider.GetRequiredService<IOptions<SmtpOptions>>().Value;
    }

    [Fact]
    public void MissingSection_GivesDefaults()
    {
        var o = Bind(new ConfigurationBuilder().Build());

        Assert.False(o.Enabled);
        Assert.Equal(25, o.Port);
        Assert.Equal(SmtpTlsMode.None, o.TlsMode);
        Assert.Equal("CDNS", o.FromName);
        Assert.Equal(15, o.TimeoutSeconds);
        Assert.Equal(string.Empty, o.SubjectPrefix);
    }

    [Fact]
    public void EnvironmentVariables_OverrideJsonValues()
    {
        // A unique prefix keeps this test's variables away from every other test.
        const string prefix = "CDNSTEST_SMTP_OVERRIDE_";
        Environment.SetEnvironmentVariable(prefix + "Smtp__Host", "env-host");
        Environment.SetEnvironmentVariable(prefix + "Smtp__TlsMode", "StartTls");
        try
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Smtp:Host"] = "file-host",
                    ["Smtp:Port"] = "587",
                    ["Smtp:TlsMode"] = "None"
                })
                .AddEnvironmentVariables(prefix)
                .Build();

            var o = Bind(configuration);
            Assert.Equal("env-host", o.Host);
            Assert.Equal(SmtpTlsMode.StartTls, o.TlsMode);
            Assert.Equal(587, o.Port);
        }
        finally
        {
            Environment.SetEnvironmentVariable(prefix + "Smtp__Host", null);
            Environment.SetEnvironmentVariable(prefix + "Smtp__TlsMode", null);
        }
    }

    [Fact]
    public void SslOnConnect_IsNotAnOption()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Smtp:TlsMode"] = "SslOnConnect" })
            .Build();

        var ex = Assert.Throws<InvalidOperationException>(() => Bind(configuration));
        Assert.Contains("Smtp:TlsMode", ex.Message);
    }

    [Theory]
    [InlineData("src/Cdns.Api/appsettings.json")]
    [InlineData("src/Cdns.Api/appsettings.Development.example.json")]
    public void CommittedSettingsFiles_Bind_Disabled_NoPassword(string relativePath)
    {
        var path = Path.Combine(BackendRoot(), relativePath);
        var configuration = new ConfigurationBuilder().AddJsonFile(path, optional: false).Build();

        var o = Bind(configuration);
        Assert.False(o.Enabled);
        Assert.Equal(25, o.Port);
        Assert.Equal(15, o.TimeoutSeconds);
        Assert.Null(configuration["Smtp:Password"]);
    }

    private static string BackendRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Cdns.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Cdns.slnx not found above the test folder.");
    }

    // ── Startup (Worker-style host, Production) ──────────────────────────

    private static IHost BuildHost(Dictionary<string, string?> smtp)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings
        {
            DisableDefaults = true,
            EnvironmentName = Environments.Production
        });
        var values = new Dictionary<string, string?>
        {
            // Never connected to: nothing in this test resolves the DbContext.
            ["ConnectionStrings:Default"] = "Host=localhost;Database=smtp_options_test_throwaway;Username=x;Password=x",
            ["Cdns:MemberSubscriptionSecret"] = "test-secret"
        };
        foreach (var (k, v) in smtp) values[k] = v;
        builder.Configuration.AddInMemoryCollection(values);
        builder.Services.AddLogging();
        builder.Services.AddInfrastructure(builder.Configuration, builder.Environment);
        return builder.Build();
    }

    [Fact]
    public async Task WorkerStyleHost_Starts_WhenDisabled_InProduction()
    {
        using var host = BuildHost(new() { ["Smtp:Enabled"] = "false" });

        await host.StartAsync();
        await host.StopAsync();
    }

    [Fact]
    public async Task Host_FailsAtStartup_NamingKey_WhenEnabledWithoutHost()
    {
        using var host = BuildHost(new()
        {
            ["Smtp:Enabled"] = "true",
            ["Smtp:FromAddress"] = "noreply@example.test"
        });

        var ex = await Assert.ThrowsAsync<OptionsValidationException>(() => host.StartAsync());
        Assert.Contains("Smtp:Host", ex.Message);
    }
}
