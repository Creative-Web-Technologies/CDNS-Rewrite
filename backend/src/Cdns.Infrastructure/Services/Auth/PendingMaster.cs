using System.Linq.Expressions;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Enums;

namespace Cdns.Infrastructure.Services.Auth;

/// <summary>The one rule for which Masters may complete a first login through eReg.</summary>
internal static class PendingMaster
{
    /// <summary>
    /// A Master that still needs eReg and is not blocked. NotActive is the normal waiting state.
    /// Active is allowed too: an administrator who unblocks a waiting Master sets that status.
    /// Suspended, Deactivated and any status added later are refused.
    /// </summary>
    public static readonly Expression<Func<MemberUser, bool>> CanActivate = u =>
        u.MemberType == MemberType.CompanyMasterMember
        && u.RequiredEregVerification
        && (u.UserStatusType == UserStatusType.NotActive || u.UserStatusType == UserStatusType.Active);

    /// <summary><see cref="CanActivate"/> for a member that is already loaded.</summary>
    public static readonly Func<MemberUser, bool> MayActivate = CanActivate.Compile();
}
