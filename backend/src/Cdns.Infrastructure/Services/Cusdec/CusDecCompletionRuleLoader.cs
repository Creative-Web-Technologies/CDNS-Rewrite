using Cdns.Application.Feature.Cusdec;
using Cdns.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Infrastructure.Services.Cusdec;

/// <summary>
/// Loads the completion-rule lookup and evaluates it against CusDec status
/// history. The SQL side is a pre-filter only: it returns status rows whose
/// normalised text is one of the rule values, from both status tables. Hidden rows
/// are included. The decision itself is made by <see cref="CompletionRuleSet"/>.
/// </summary>
public static class CusDecCompletionRuleLoader
{
    public static async Task<CompletionRuleSet> LoadRulesAsync(CdnsDbContext db, CancellationToken ct)
    {
        var rules = await db.CusDecCompletionRules
            .AsNoTracking()
            .Select(r => new CompletionRule(r.StatusValue, r.OfficeCode, r.CountsAsExit))
            .ToListAsync(ct);
        return new CompletionRuleSet(rules);
    }

    /// <summary>
    /// Evaluates each CusDec. The result has an entry for every requested id; the
    /// value is null when no status row matches the rules (cannot complete, not exited).
    /// </summary>
    public static async Task<Dictionary<long, CompletionRuleMatch?>> EvaluateAsync(
        CdnsDbContext db,
        CompletionRuleSet rules,
        IEnumerable<(long CusDecId, string? Office)> cusDecs,
        CancellationToken ct)
    {
        var offices = cusDecs.ToDictionary(c => c.CusDecId, c => c.Office);
        var result = offices.Keys.ToDictionary(id => id, _ => (CompletionRuleMatch?)null);
        var keys = rules.StatusKeys.ToArray();
        if (keys.Length == 0 || offices.Count == 0) return result;

        var ids = offices.Keys.ToArray();

        var docRows = await db.CusDecStatuses
            .Where(s => s.CusDecId != null && ids.Contains(s.CusDecId.Value)
                     && s.Status != null && keys.Contains(s.Status.Trim().ToLower()))
            .Select(s => new { Id = s.CusDecId!.Value, s.Status, At = s.StatusDateTime })
            .ToListAsync(ct);

        var inspectRows = await db.CusDecInspectStatuses
            .Where(s => s.CusDecId != null && ids.Contains(s.CusDecId.Value)
                     && s.Status != null && keys.Contains(s.Status.Trim().ToLower()))
            .Select(s => new { Id = s.CusDecId!.Value, s.Status, At = s.StatusDateTime })
            .ToListAsync(ct);

        foreach (var group in docRows.Concat(inspectRows).GroupBy(r => r.Id))
        {
            result[group.Key] = rules.Evaluate(
                group.Select(r => (r.Status, r.At)), offices[group.Key]);
        }

        return result;
    }
}
