namespace Cdns.Application.Feature.Cusdec;

/// <summary>
/// One row of the <c>cus_dec_completion_rules</c> lookup. A status history row
/// "matches" when its status text equals <see cref="StatusValue"/> (trimmed,
/// case-insensitive) and the rule's office is empty (all offices) or equals the
/// CusDec's office. <see cref="CountsAsExit"/> decides whether a match means the
/// declaration has exited; every match allows the Complete action.
/// </summary>
public sealed record CompletionRule(string StatusValue, string? OfficeCode, bool CountsAsExit);

/// <summary>The newest matching history row for one CusDec.</summary>
public sealed record CompletionRuleMatch(bool CountsAsExit, DateTime? At);

/// <summary>
/// The single shared rule behind "exited" and "can complete". Pure and
/// database-free: the Infrastructure loader reads the lookup table and the status
/// rows, then calls this type. Rules are read fresh per request, so a row inserted
/// later applies without a restart or code change.
/// </summary>
public sealed class CompletionRuleSet
{
    private readonly IReadOnlyList<(string Key, string Office, bool CountsAsExit)> _rules;

    public CompletionRuleSet(IEnumerable<CompletionRule> rules)
    {
        _rules = rules
            .Select(r => (Key: Normalise(r.StatusValue), Office: Normalise(r.OfficeCode), r.CountsAsExit))
            .Where(r => r.Key.Length > 0)
            .ToList();
    }

    /// <summary>Normalised status values, for the database pre-filter (IN list).</summary>
    public IReadOnlyCollection<string> StatusKeys =>
        _rules.Select(r => r.Key).Distinct().ToList();

    /// <summary>Trim, then lower-case. Applied to rule values, stored statuses and offices.</summary>
    public static string Normalise(string? value) => value?.Trim().ToLower() ?? string.Empty;

    /// <summary>
    /// Evaluates the status history of one CusDec. <paramref name="rows"/> holds
    /// every status row from both tables, hidden rows included. Returns null when
    /// no row matches. When matches exist, <see cref="CompletionRuleMatch.CountsAsExit"/>
    /// comes from the newest dated matching row. A match with no date counts as
    /// an exit only if every matching rule for it says so.
    /// </summary>
    public CompletionRuleMatch? Evaluate(
        IEnumerable<(string? Status, DateTime? At)> rows, string? office)
    {
        var officeKey = Normalise(office);
        CompletionRuleMatch? latest = null;
        var undatedExit = true;
        var anyUndated = false;

        foreach (var row in rows)
        {
            var matched = MatchingRules(row.Status, officeKey).ToList();
            if (matched.Count == 0) continue;

            var exits = matched.All(r => r.CountsAsExit);
            if (row.At is { } at)
            {
                if (latest is null || at > latest.At)
                    latest = new CompletionRuleMatch(exits, at);
            }
            else
            {
                anyUndated = true;
                undatedExit &= exits;
            }
        }

        if (latest is not null) return latest;
        return anyUndated ? new CompletionRuleMatch(undatedExit, null) : null;
    }

    /// <summary>
    /// The earliest dated status row that matches an exit rule (every matching rule
    /// says exit, the same test <see cref="Evaluate"/> uses). Null when no dated row
    /// matches an exit rule. Undated rows cannot give a time and are ignored.
    /// </summary>
    public DateTime? FirstExitAt(IEnumerable<(string? Status, DateTime? At)> rows, string? office)
    {
        var officeKey = Normalise(office);
        DateTime? first = null;
        foreach (var row in rows)
        {
            if (row.At is not { } at) continue;
            var matched = MatchingRules(row.Status, officeKey).ToList();
            if (matched.Count == 0 || !matched.All(r => r.CountsAsExit)) continue;
            if (first is null || at < first) first = at;
        }
        return first;
    }

    private IEnumerable<(string Key, string Office, bool CountsAsExit)> MatchingRules(
        string? status, string officeKey)
    {
        var key = Normalise(status);
        if (key.Length == 0) yield break;

        foreach (var r in _rules)
        {
            if (r.Key != key) continue;
            if (r.Office.Length == 0 || r.Office == officeKey)
                yield return r;
        }
    }
}
