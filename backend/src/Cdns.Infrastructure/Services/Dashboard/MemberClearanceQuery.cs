using Cdns.Application.Feature.Dashboard;
using Cdns.Domain.Entities.CusdecTables;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Services.Cusdec;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Infrastructure.Services.Dashboard;

/// <summary>
/// Member-only clearance time for the member dashboard's "Total clearances" card.
/// Rules:
/// <list type="bullet">
/// <item>Declarations the signed-in member claimed or completed, on either side.
/// A side that is disclaimed is ignored (a declaration disclaimed on one side can
/// still count through the other side).</item>
/// <item>Not filtered by current subscriptions. Each declaration is one row, so it
/// counts once even if the member claimed or completed both sides.</item>
/// <item>Exit uses the shared completion rule (same check as the rest of the dashboard).
/// Time runs from the registration date to the first dated status row that matches an
/// exit rule. Both status tables are read.</item>
/// </list>
/// The database filters declarations; the rule evaluation and the time rules are in
/// <see cref="MemberClearances"/>. Plain EF Core LINQ, no raw SQL.
/// </summary>
internal static class MemberClearanceQuery
{
    public static async Task<MemberClearanceSummary> LoadAsync(
        CdnsDbContext db, long memberId, CancellationToken ct)
    {
        var declarations = db.CusDecs
            .Where(c =>
                ((c.DeclarantClaimedById == memberId || c.DeclarantCompletedById == memberId)
                    && c.DeclarantDisclaimedById == null)
                || ((c.ConsigneeClaimedById == memberId || c.ConsigneeCompletedById == memberId)
                    && c.ConsigneeDisclaimedById == null));

        return MemberClearances.Build(await InputsAsync(db, declarations, ct));
    }

    /// <summary>
    /// Loads the clearance inputs (registration, exit match, first exit row) for the given
    /// declarations. Shared by the member and master clearance cards.
    /// </summary>
    internal static async Task<IReadOnlyList<MemberClearanceInput>> InputsAsync(
        CdnsDbContext db, IQueryable<CusDec> declarationSource, CancellationToken ct)
    {
        var declarations = await declarationSource
            .Select(c => new
            {
                c.OfficeCode,
                c.RegistrationDate,
                Statuses = db.CusDecStatuses
                    .Where(s => s.CusDecId == c.CusDecId)
                    .Select(s => new { s.Status, s.StatusDateTime })
                    .ToList(),
                InspectStatuses = db.CusDecInspectStatuses
                    .Where(s => s.CusDecId == c.CusDecId)
                    .Select(s => new { s.Status, s.StatusDateTime })
                    .ToList(),
            })
            .ToListAsync(ct);

        var rules = await CusDecCompletionRuleLoader.LoadRulesAsync(db, ct);

        return declarations.Select(d =>
        {
            var rows = d.Statuses
                .Select(s => ((string?)s.Status, (DateTime?)s.StatusDateTime))
                .Concat(d.InspectStatuses.Select(s => ((string?)s.Status, (DateTime?)s.StatusDateTime)))
                .ToList();
            return new MemberClearanceInput(
                d.RegistrationDate,
                rules.Evaluate(rows, d.OfficeCode),
                rules.FirstExitAt(rows, d.OfficeCode));
        }).ToList();
    }
}
