using Cdns.Application.Interfaces;
using Cdns.Domain.Enums;

namespace Cdns.Worker;

/// <summary>
/// The Worker has no signed-in member. This is registered only so that the shared services can be
/// checked when the Worker starts; a job that asks for the current member is a bug, and it throws.
/// </summary>
internal sealed class NoCurrentUser : ICurrentUser
{
    public bool IsAuthenticated => false;
    public long MemberId => throw NoMember();
    public string UserName => throw NoMember();
    public MemberType MemberType => throw NoMember();

    private static InvalidOperationException NoMember() => new("There is no signed-in member in the Worker.");
}
