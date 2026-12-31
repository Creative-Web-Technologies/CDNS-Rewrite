using Cdns.Domain.Entities.MemberSignupTables;

namespace Cdns.Domain.Entities.MemberLoginTables;

public class MemberLoginSession
{
    public long MemberLoginSessionId { get; set; }

    public long MemberId { get; set; }
    public Member Member { get; set; } = null!;

    /// <summary>SecretToken.Hash of the id in the browser's cookie. The id itself is never stored.</summary>
    public string SessionIdHash { get; set; } = null!;
    public string UserName { get; set; } = null!;
    public string? Key { get; set; }
    public DateTimeOffset LoginDateTime { get; set; }
}