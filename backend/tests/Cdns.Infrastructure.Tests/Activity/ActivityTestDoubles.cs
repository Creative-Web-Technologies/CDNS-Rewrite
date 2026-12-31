using Cdns.Application.Interfaces;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Services.Activity;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cdns.Infrastructure.Tests.Activity;

internal static class ActivityTestDoubles
{
    /// <summary>
    /// The real logger. Its scope resolves the given in-memory context, so rows written by the
    /// logger are visible to the test through the same context.
    /// </summary>
    public static MemberActivityLogger RealLogger(
        CdnsDbContext db, HttpContextAccessor? http = null, TimeProvider? clock = null) =>
        new(ScopeFactoryFor(db), http ?? new HttpContextAccessor(), NullLogger<MemberActivityLogger>.Instance,
            clock ?? TimeProvider.System);

    public static IServiceScopeFactory ScopeFactoryFor(CdnsDbContext db) =>
        new ServiceCollection()
            .AddSingleton(db)
            .BuildServiceProvider()
            .GetRequiredService<IServiceScopeFactory>();

    public static string NewDbName() => Guid.NewGuid().ToString("N");
}

/// <summary>Records every call instead of writing, so tests can assert on the events themselves.</summary>
internal sealed class RecordingActivityLogger : IMemberActivityLogger
{
    public List<(long MemberId, MemberActivityEvent Event, string Operation, string? Reason)> Calls { get; } = new();

    public Task LogAsync(long memberId, MemberActivityEvent activityEvent, string operation, string? reason = null)
    {
        Calls.Add((memberId, activityEvent, operation, reason));
        return Task.CompletedTask;
    }
}

/// <summary>A scope factory that always fails, to simulate the activity store being unavailable.</summary>
internal sealed class ThrowingScopeFactory : IServiceScopeFactory
{
    public IServiceScope CreateScope() => throw new InvalidOperationException("activity store unavailable");
}
