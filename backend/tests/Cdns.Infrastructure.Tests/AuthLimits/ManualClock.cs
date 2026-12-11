using Microsoft.Extensions.Caching.Memory;

namespace Cdns.Infrastructure.Tests.AuthLimits;

/// <summary>A clock the test moves by hand. The stores decide expiry from it.</summary>
internal sealed class ManualClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 12, 9, 8, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

internal static class TestCache
{
    public static IMemoryCache Create() => new MemoryCache(new MemoryCacheOptions());
}
