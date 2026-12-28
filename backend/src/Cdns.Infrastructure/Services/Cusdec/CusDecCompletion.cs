using Cdns.Domain.Entities.CompanySubscriptionManagement;
using Cdns.Domain.Entities.CusdecTables;
using Cdns.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Infrastructure.Services.Cusdec;

/// <summary>The two sides of a CusDec. Each is acknowledged and completed on its own.</summary>
internal enum CusDecSide
{
    Declarant,
    Consignee,
}

/// <summary>
/// Completing, reopening and releasing one side of a CusDec, shared by the Complete and Reopen
/// buttons, by automatic completion and by a Master releasing a member's claims. Every write is one
/// conditional UPDATE. PostgreSQL checks the conditions again under the row lock, so when two
/// writers race for a side only one matches.
/// </summary>
internal static class CusDecCompletion
{
    /// <summary>Acknowledged by this member, not disclaimed and not completed.</summary>
    public static IQueryable<CusDec> OpenFor(IQueryable<CusDec> cusDecs, CusDecSide side, long memberId) =>
        side == CusDecSide.Declarant
            ? cusDecs.Where(c => c.DeclarantClaimedById == memberId
                && c.DeclarantDisclaimedById == null && c.DeclarantCompletedDateTime == null)
            : cusDecs.Where(c => c.ConsigneeClaimedById == memberId
                && c.ConsigneeDisclaimedById == null && c.ConsigneeCompletedDateTime == null);

    /// <summary>
    /// Ready for automatic completion: open, not blocked, finished, and acknowledged by the holder
    /// of one of the given subscriptions to that side's company.
    /// </summary>
    public static IQueryable<CusDec> ReadyForAutomatic(
        CdnsDbContext db, CusDecFinishingRules rules, IQueryable<CusDec> cusDecs, CusDecSide side,
        IQueryable<MemberSubscription> subscriptions) =>
        CusDecOutcomes.Finished(db, rules, side == CusDecSide.Declarant
            ? cusDecs.Where(c => c.DeclarantClaimedById != null
                && c.DeclarantDisclaimedById == null && c.DeclarantCompletedDateTime == null
                && !c.DeclarantAutoCompleteBlocked
                && subscriptions.Any(s => s.MemberId == c.DeclarantClaimedById && s.CompanyId == c.DeclarantCompanyId))
            : cusDecs.Where(c => c.ConsigneeClaimedById != null
                && c.ConsigneeDisclaimedById == null && c.ConsigneeCompletedDateTime == null
                && !c.ConsigneeAutoCompleteBlocked
                && subscriptions.Any(s => s.MemberId == c.ConsigneeClaimedById && s.CompanyId == c.ConsigneeCompanyId)));

    public static Task<int> CompleteAsync(
        IQueryable<CusDec> cusDecs, CusDecSide side, long memberId, DateTime now, CancellationToken ct) =>
        side == CusDecSide.Declarant
            ? cusDecs.ExecuteUpdateAsync(s => s
                .SetProperty(c => c.DeclarantCompletedById, (long?)memberId)
                .SetProperty(c => c.DeclarantCompletedDateTime, (DateTime?)now), ct)
            : cusDecs.ExecuteUpdateAsync(s => s
                .SetProperty(c => c.ConsigneeCompletedById, (long?)memberId)
                .SetProperty(c => c.ConsigneeCompletedDateTime, (DateTime?)now), ct);

    /// <summary>
    /// Reopens a side this member acknowledged. The same UPDATE blocks automatic completion, so
    /// the job cannot complete it again, whether the setting is on or off.
    /// </summary>
    public static Task<int> ReopenAsync(
        IQueryable<CusDec> cusDecs, CusDecSide side, long memberId, CancellationToken ct) =>
        side == CusDecSide.Declarant
            ? cusDecs
                .Where(c => c.DeclarantClaimedById == memberId && c.DeclarantCompletedDateTime != null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(c => c.DeclarantCompletedById, (long?)null)
                    .SetProperty(c => c.DeclarantCompletedDateTime, (DateTime?)null)
                    .SetProperty(c => c.DeclarantAutoCompleteBlocked, true), ct)
            : cusDecs
                .Where(c => c.ConsigneeClaimedById == memberId && c.ConsigneeCompletedDateTime != null)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(c => c.ConsigneeCompletedById, (long?)null)
                    .SetProperty(c => c.ConsigneeCompletedDateTime, (DateTime?)null)
                    .SetProperty(c => c.ConsigneeAutoCompleteBlocked, true), ct);

    /// <summary>
    /// Puts an open side back to New. It matches only the claim made at <paramref name="claimedAt"/>,
    /// so an old page cannot release a newer claim. The same UPDATE clears the automatic completion
    /// block, which belonged to the released claim. The caller limits the CusDecs to its companies.
    /// </summary>
    public static Task<int> ReleaseAsync(
        IQueryable<CusDec> cusDecs, CusDecSide side, long memberId, DateTime? claimedAt, CancellationToken ct) =>
        side == CusDecSide.Declarant
            ? OpenFor(cusDecs, side, memberId)
                .Where(c => c.DeclarantClaimedDateTime == claimedAt)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(c => c.DeclarantClaimedById, (long?)null)
                    .SetProperty(c => c.DeclarantClaimedDateTime, (DateTime?)null)
                    .SetProperty(c => c.DeclarantAutoCompleteBlocked, false), ct)
            : OpenFor(cusDecs, side, memberId)
                .Where(c => c.ConsigneeClaimedDateTime == claimedAt)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(c => c.ConsigneeClaimedById, (long?)null)
                    .SetProperty(c => c.ConsigneeClaimedDateTime, (DateTime?)null)
                    .SetProperty(c => c.ConsigneeAutoCompleteBlocked, false), ct);

    /// <summary>Keeps automatic completion away from these sides. The Complete button still works.</summary>
    public static Task<int> BlockAsync(IQueryable<CusDec> cusDecs, CusDecSide side, CancellationToken ct) =>
        side == CusDecSide.Declarant
            ? cusDecs.ExecuteUpdateAsync(s => s.SetProperty(c => c.DeclarantAutoCompleteBlocked, true), ct)
            : cusDecs.ExecuteUpdateAsync(s => s.SetProperty(c => c.ConsigneeAutoCompleteBlocked, true), ct);

    /// <summary>
    /// Whether the member's setting is on, read after locking the member's row for the rest of the
    /// transaction. Turning the setting on locks the same row, so an acknowledgement made at that
    /// moment is either seen by it or sees the setting on. Without this, one could slip between.
    /// </summary>
    public static async Task<bool> LockSettingAsync(CdnsDbContext db, long memberId, CancellationToken ct)
    {
        await db.Members.Where(m => m.MemberId == memberId)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.AutoCompleteEnabledAt, m => m.AutoCompleteEnabledAt), ct);
        return await db.Members.AnyAsync(m => m.MemberId == memberId && m.AutoCompleteEnabledAt != null, ct);
    }
}
