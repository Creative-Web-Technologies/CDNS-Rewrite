using Cdns.Application.Interfaces;
using Cdns.Infrastructure.ExternalServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Cdns.Infrastructure.Tests.Ereg;

/// <summary>Which reader the eReg sync gets. The fake one writes made-up companies, so it is for Development only.</summary>
public class EregTradeUserSourceSetupTests
{
    private static async Task<IReadOnlyList<Type>> SourcesAsync(string environment, string? source)
    {
        await using var app = EregSetupTests.Services(environment, null, ("EregSync:Source", source));
        await using var scope = app.CreateAsyncScope();
        return scope.ServiceProvider.GetServices<IEregTradeUserSource>().Select(s => s.GetType()).ToList();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Fake")]
    [InlineData("fake")]
    public async Task Development_UsesTheFake(string? source) =>
        Assert.Equal([typeof(FakeEregTradeUserSource)], await SourcesAsync(Environments.Development, source));

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("Testing")]
    public async Task OutsideDevelopment_NothingTurnsTheFakeOn(string environment)
    {
        foreach (var source in new[] { null, "", "Fake", "fake", "anything" })
            Assert.Empty(await SourcesAsync(environment, source));
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task MariaDb_IsUsedWhereverItIsConfigured(string environment) =>
        Assert.Equal([typeof(MariaDbEregTradeUserSource)], await SourcesAsync(environment, "MariaDb"));

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task TheLoginEregService_IsRegisteredOnce(string environment)
    {
        await using var app = EregSetupTests.Services(environment, null);
        await using var scope = app.CreateAsyncScope();
        Assert.Single(scope.ServiceProvider.GetServices<IEregService>());
    }
}
