using Cdns.Domain.Entities.CusdecTables;
using Cdns.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Infrastructure.Services.Cusdec;

/// <summary>How a CusDec finished, from its newest finishing row.</summary>
internal enum CusDecOutcome
{
    /// <summary>No finishing row: not exited, not cancelled, and it cannot be completed.</summary>
    None,
    Exited,
    Cancelled,
}

/// <summary>A status row whose text matches a completion rule.</summary>
internal sealed class CusDecFinishingRow
{
    public required long CusDecId { get; init; }
    public required long Id { get; init; }
    public DateTime? At { get; init; }
    public required bool IsInspection { get; init; }

    public required bool CountsAsExit { get; init; }
}

/// <summary>
/// A CusDec and its newest finishing row. <see cref="CountsAsExit"/> is true for exited,
/// false for cancelled and null when it has no finishing row.
/// </summary>
internal sealed class CusDecWithOutcome
{
    public required CusDec CusDec { get; init; }
    public bool? CountsAsExit { get; init; }
}

/// <summary>
/// The rows of <c>cus_dec_completion_rules</c>, ready to use as query parameters. A rule with
/// no office is for all offices. When several rules match a status row, it is an exit only if
/// all of them say so.
/// </summary>
internal sealed class CusDecFinishingRules
{
    /// <summary>Between the word and the office in a key, so the two cannot run together.</summary>
    public const string Separator = "\n";

    /// <summary>Words that finish a CusDec in every office, and word + office keys for one office.</summary>
    public string[] Words { get; }
    public string[] OfficeKeys { get; }

    /// <summary>The part of those that is a cancellation, not an exit.</summary>
    public string[] CancelWords { get; }
    public string[] CancelOfficeKeys { get; }

    public CusDecFinishingRules(IEnumerable<CusDecCompletionRule> rules)
    {
        var all = rules
            .Select(r => (Word: Normalise(r.StatusValue), Office: Normalise(r.OfficeCode), r.CountsAsExit))
            .Where(r => r.Word.Length > 0)
            .ToList();
        var everywhere = all.Where(r => r.Office.Length == 0).ToList();
        var oneOffice = all.Where(r => r.Office.Length > 0).ToList();

        Words = everywhere.Select(r => r.Word).Distinct().ToArray();
        CancelWords = everywhere.Where(r => !r.CountsAsExit).Select(r => r.Word).Distinct().ToArray();
        OfficeKeys = oneOffice.Select(r => r.Word + Separator + r.Office).Distinct().ToArray();
        CancelOfficeKeys = oneOffice.Where(r => !r.CountsAsExit)
            .Select(r => r.Word + Separator + r.Office).Distinct().ToArray();
    }

    /// <summary>Read fresh each time, so a rule added later applies without a restart.</summary>
    public static async Task<CusDecFinishingRules> LoadAsync(CdnsDbContext db, CancellationToken ct) =>
        new(await db.CusDecCompletionRules.AsNoTracking().ToListAsync(ct));

    private static string Normalise(string? value) => value?.Trim().ToLowerInvariant() ?? string.Empty;
}

/// <summary>
/// The one rule for exited and cancelled, used by the CusDec pages, the Complete check, both
/// dashboards and clearance time. <c>cus_dec_completion_rules</c> decides which statuses
/// finish a CusDec, and the newest finishing row wins: <c>counts_as_exit</c> true means
/// exited, false means cancelled. It reads ASYCUDA's own words from both CusDec status
/// tables, hidden rows included, ignoring capitals and outer spaces. It never reads
/// containers or status mappings. The status rows are read in the database only.
/// </summary>
internal static class CusDecOutcomes
{
    /// <summary>Every finishing row. Always narrow this to a CusDec before running it.</summary>
    public static IQueryable<CusDecFinishingRow> FinishingRows(CdnsDbContext db, CusDecFinishingRules rules)
    {
        var statuses = db.CusDecStatuses
            .Where(s => s.CusDecId != null && s.Status != null)
            .Select(s => new
            {
                CusDecId = s.CusDecId!.Value, Id = s.CusDecStatusId, At = s.StatusDateTime,
                IsInspection = false, Word = s.Status!.Trim().ToLower(),
            })
            .Concat(db.CusDecInspectStatuses
                .Where(s => s.CusDecId != null && s.Status != null)
                .Select(s => new
                {
                    CusDecId = s.CusDecId!.Value, Id = s.CusDecInspectStatusId, At = s.StatusDateTime,
                    IsInspection = true, Word = s.Status.Trim().ToLower(),
                }));

        var (words, officeKeys) = (rules.Words, rules.OfficeKeys);
        var (cancelWords, cancelOfficeKeys) = (rules.CancelWords, rules.CancelOfficeKeys);

        return from s in statuses
               join c in db.CusDecs on s.CusDecId equals c.CusDecId
               let officeKey = s.Word + CusDecFinishingRules.Separator
                   + (c.OfficeCode == null ? "" : c.OfficeCode.Trim().ToLower())
               where words.Contains(s.Word) || officeKeys.Contains(officeKey)
               select new CusDecFinishingRow
               {
                   CusDecId = s.CusDecId,
                   Id = s.Id,
                   At = s.At,
                   IsInspection = s.IsInspection,
                   CountsAsExit = !(cancelWords.Contains(s.Word) || cancelOfficeKeys.Contains(officeKey)),
               };
    }

    /// <summary>
    /// The given CusDecs, each with its outcome. The order is the same as for the current
    /// status (<see cref="CusDecStatusRow.NewestFirst"/>): newest date, then highest id, then
    /// document before inspection. An undated row counts only when no finishing row is dated.
    /// </summary>
    /// <remarks>
    /// One small index lookup per CusDec. A join would make PostgreSQL number the rows of the
    /// whole status table, for every company.
    /// </remarks>
    public static IQueryable<CusDecWithOutcome> For(
        CdnsDbContext db, CusDecFinishingRules rules, IQueryable<CusDec> cusDecs)
    {
        var finishing = FinishingRows(db, rules);
        return cusDecs.Select(c => new CusDecWithOutcome
        {
            CusDec = c,
            CountsAsExit = finishing
                .Where(r => r.CusDecId == c.CusDecId)
                .OrderBy(r => r.At == null)
                .ThenByDescending(r => r.At)
                .ThenByDescending(r => r.Id)
                .ThenBy(r => r.IsInspection)
                .Select(r => (bool?)r.CountsAsExit)
                .FirstOrDefault(),
        });
    }

    /// <summary>
    /// The given CusDecs that are finished, exited or cancelled, and so may be completed. Used by
    /// the Complete button and by automatic completion.
    /// </summary>
    public static IQueryable<CusDec> Finished(
        CdnsDbContext db, CusDecFinishingRules rules, IQueryable<CusDec> cusDecs) =>
        For(db, rules, cusDecs).Where(x => x.CountsAsExit != null).Select(x => x.CusDec);

    /// <summary>The outcome of each given CusDec, for one page of the list or one CusDec.</summary>
    public static async Task<Dictionary<long, CusDecOutcome>> LoadAsync(
        CdnsDbContext db, IEnumerable<long> cusDecIds, CancellationToken ct)
    {
        var ids = cusDecIds.Distinct().ToArray();
        var rules = await CusDecFinishingRules.LoadAsync(db, ct);
        var rows = await For(db, rules, db.CusDecs.Where(c => ids.Contains(c.CusDecId)))
            .Select(x => new { x.CusDec.CusDecId, x.CountsAsExit })
            .ToListAsync(ct);

        return rows.ToDictionary(r => r.CusDecId, r => r.CountsAsExit switch
        {
            true => CusDecOutcome.Exited,
            false => CusDecOutcome.Cancelled,
            null => CusDecOutcome.None,
        });
    }

    public static async Task<CusDecOutcome> LoadAsync(CdnsDbContext db, long cusDecId, CancellationToken ct) =>
        (await LoadAsync(db, [cusDecId], ct)).GetValueOrDefault(cusDecId);
}
