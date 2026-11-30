using Cdns.Application.Feature.Support;
using Cdns.Application.Interfaces;

namespace Cdns.Infrastructure.Services.Support;

/// <summary>Picks the cached support tree for the current member's portal.</summary>
public sealed class SupportService : ISupportService
{
    private readonly SupportContentCache _cache;
    private readonly ICurrentUser _currentUser;

    public SupportService(SupportContentCache cache, ICurrentUser currentUser)
    {
        _cache = cache;
        _currentUser = currentUser;
    }

    public ChatNode GetSupportTree() => _cache.Get(_currentUser.MemberType);
}
