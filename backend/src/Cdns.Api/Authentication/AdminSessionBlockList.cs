using Microsoft.Extensions.Caching.Memory;

namespace Cdns.Api.Authentication;

public sealed class AdminSessionBlockList
{
    private const string KeyPrefix = "blocked-admin-session:";
    private readonly IMemoryCache _cache;

    public AdminSessionBlockList(IMemoryCache cache)
    {
        _cache = cache;
    }

    public void Block(string sessionId, DateTimeOffset expiresAt)
    {
        _cache.Set(KeyPrefix + sessionId, true, expiresAt);
    }

    public bool IsBlocked(string sessionId)
    {
        return _cache.TryGetValue(KeyPrefix + sessionId, out _);
    }
}
