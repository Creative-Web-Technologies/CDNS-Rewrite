using Cdns.Worker;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace Cdns.Infrastructure.Tests.Sync;

// Pure tests (no database) for binding the worker timing from the "Sync" configuration section.
public class SyncOptionsTests
{
    private static SyncOptions Bind(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var options = new SyncOptions();
        configuration.GetSection(SyncOptions.SectionName).Bind(options);
        return options;
    }

    [Fact]
    public void Defaults_AreThePreviouslyHardCodedValues_WhenTheSectionIsMissing()
    {
        var options = Bind(new Dictionary<string, string?>());

        Assert.Equal(TimeSpan.FromMinutes(10), options.Interval);
        Assert.Equal(TimeSpan.FromHours(3), options.Overlap);
        Assert.Equal(TimeSpan.FromHours(26), options.FirstRunLookback);
        Assert.Equal(TimeSpan.FromHours(1), options.PaymentSummaryInterval);
        Assert.Equal(TimeSpan.FromMinutes(10), options.PaymentSummaryInitialDelay);
        Assert.True(options.IsValid());
    }

    [Fact]
    public void Binds_TimeSpanStrings_FromTheSyncSection()
    {
        var options = Bind(new Dictionary<string, string?>
        {
            ["Sync:Interval"] = "00:05:00",
            ["Sync:Overlap"] = "01:30:00",
            ["Sync:FirstRunLookback"] = "1.02:00:00",
            ["Sync:PaymentSummaryInterval"] = "02:00:00",
            ["Sync:PaymentSummaryInitialDelay"] = "00:00:00",
        });

        Assert.Equal(TimeSpan.FromMinutes(5), options.Interval);
        Assert.Equal(TimeSpan.FromMinutes(90), options.Overlap);
        Assert.Equal(TimeSpan.FromHours(26), options.FirstRunLookback);
        Assert.Equal(TimeSpan.FromHours(2), options.PaymentSummaryInterval);
        Assert.Equal(TimeSpan.Zero, options.PaymentSummaryInitialDelay);
        Assert.True(options.IsValid());
    }

    [Fact]
    public void Register_BindsTheSection_AndRejectsAnInvalidValueWhenResolved()
    {
        static IOptions<SyncOptions> Resolve(string interval)
        {
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Sync:Interval"] = interval })
                .Build();
            var services = new ServiceCollection();
            SyncOptions.Register(services, configuration);
            return services.BuildServiceProvider().GetRequiredService<IOptions<SyncOptions>>();
        }

        var good = Resolve("00:07:00");
        Assert.Equal(TimeSpan.FromMinutes(7), good.Value.Interval);
        Assert.Equal(TimeSpan.FromHours(3), good.Value.Overlap); // unset keys keep their defaults

        var bad = Resolve("00:00:00");
        Assert.Throws<OptionsValidationException>(() => bad.Value);
    }

    [Theory]
    [InlineData("Sync:Interval", "00:00:00")]
    [InlineData("Sync:PaymentSummaryInterval", "00:00:00")]
    [InlineData("Sync:FirstRunLookback", "00:00:00")]
    [InlineData("Sync:Overlap", "-00:01:00")]
    [InlineData("Sync:PaymentSummaryInitialDelay", "-00:01:00")]
    public void IsValid_RejectsZeroIntervalsAndNegativeDelays(string key, string value)
    {
        var options = Bind(new Dictionary<string, string?> { [key] = value });

        Assert.False(options.IsValid());
    }
}
