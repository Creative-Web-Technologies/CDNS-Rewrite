using Cdns.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Infrastructure.Services.Cusdec;

/// <summary>One status row, from the document or the inspection table.</summary>
internal sealed record CusDecStatusRow
{
    public required long Id { get; init; }
    public string? Status { get; init; }
    public string? Description { get; init; }
    public DateTime? At { get; init; }
    public required bool IsInspection { get; init; }

    /// <summary>
    /// The one order used by the list, Details and Tracking: newest date first, then highest
    /// id, then document before inspection. Undated rows come last. The first visible row in
    /// this order is the current status.
    /// </summary>
    public static readonly IComparer<CusDecStatusRow> NewestFirst = Comparer<CusDecStatusRow>.Create((a, b) =>
    {
        if ((a.At is null) != (b.At is null)) return a.At is null ? 1 : -1;
        var byDate = Nullable.Compare(b.At, a.At);
        if (byDate != 0) return byDate;
        var byId = b.Id.CompareTo(a.Id);
        return byId != 0 ? byId : a.IsInspection.CompareTo(b.IsInspection);
    });
}

/// <summary>The current status of one CusDec. All values are null when it has no visible row.</summary>
internal sealed record CusDecCurrentStatus(string? Status, string? Description, DateTime? At)
{
    public static readonly CusDecCurrentStatus None = new(null, null, null);
}

/// <summary>
/// Finds the current status without loading the whole history (one production CusDec has
/// 34 375 rows). It reads the newest 20 rows of each table. It reads further, 200 rows and
/// then the rest, only for a CusDec and table where those rows were all hidden and an unread
/// row could still be the newest visible one.
/// </summary>
internal sealed class CusDecCurrentStatusReader(CdnsDbContext db, CusDecStatusLabels labels)
{
    // null = all remaining rows.
    private static readonly int?[] ReadSizes = [20, 200, null];

    public async Task<CusDecCurrentStatus> ReadAsync(long cusDecId, string? office, CancellationToken ct)
    {
        // Dated rows first: this uses the (cus_dec_id, status_date_time) index. Undated rows
        // count only when no dated row is visible.
        var row = await FindAsync(cusDecId, office, dated: true, ct)
            ?? await FindAsync(cusDecId, office, dated: false, ct);
        if (row is null) return CusDecCurrentStatus.None;

        var label = labels.Resolve(row.Status, row.Description, office)!;
        return new CusDecCurrentStatus(label.Status, label.Description, row.At);
    }

    private async Task<CusDecStatusRow?> FindAsync(long cusDecId, string? office, bool dated, CancellationToken ct)
    {
        TableRead[] tables =
        [
            new(DatedOrNot(Documents(db, cusDecId), dated)),
            new(DatedOrNot(Inspections(db, cusDecId), dated)),
        ];

        CusDecStatusRow? newest = null;
        foreach (var size in ReadSizes)
        {
            foreach (var table in tables.Where(t => !t.Done))
                await table.ReadAsync(size, r => labels.Resolve(r.Status, r.Description, office) is not null, ct);

            newest = tables
                .Select(t => t.FirstVisible)
                .OfType<CusDecStatusRow>()
                .Order(CusDecStatusRow.NewestFirst)
                .FirstOrDefault();

            // A table is also done when its unread rows are all older than the row found.
            foreach (var table in tables)
                table.Done = table.Done || table.FirstVisible is not null
                    || (newest is not null && CusDecStatusRow.NewestFirst.Compare(newest, table.LastRead) < 0);
            if (tables.All(t => t.Done)) break;
        }
        return newest;
    }

    // Two plain conditions, not "is dated = parameter", so PostgreSQL can use the index.
    private static IQueryable<CusDecStatusRow> DatedOrNot(IQueryable<CusDecStatusRow> rows, bool dated) =>
        dated ? rows.Where(r => r.At != null) : rows.Where(r => r.At == null);

    public static IQueryable<CusDecStatusRow> Documents(CdnsDbContext db, long cusDecId) =>
        db.CusDecStatuses
            .Where(s => s.CusDecId == cusDecId)
            .Select(s => new CusDecStatusRow
            {
                Id = s.CusDecStatusId, Status = s.Status, Description = s.Description,
                At = s.StatusDateTime, IsInspection = false,
            });

    public static IQueryable<CusDecStatusRow> Inspections(CdnsDbContext db, long cusDecId) =>
        db.CusDecInspectStatuses
            .Where(s => s.CusDecId == cusDecId)
            .Select(s => new CusDecStatusRow
            {
                Id = s.CusDecInspectStatusId, Status = s.Status, Description = s.Description,
                At = s.StatusDateTime, IsInspection = true,
            });

    /// <summary>Reads one table for one CusDec, newest first, a batch at a time.</summary>
    private sealed class TableRead(IQueryable<CusDecStatusRow> rows)
    {
        private int _read;

        public CusDecStatusRow? FirstVisible { get; private set; }
        public CusDecStatusRow? LastRead { get; private set; }
        public bool Done { get; set; }

        public async Task ReadAsync(int? size, Func<CusDecStatusRow, bool> isVisible, CancellationToken ct)
        {
            IQueryable<CusDecStatusRow> query = rows.OrderByDescending(r => r.At).ThenByDescending(r => r.Id);
            if (_read > 0) query = query.Skip(_read);
            if (size is { } take) query = query.Take(take);

            var batch = await query.ToListAsync(ct);
            _read += batch.Count;
            LastRead = batch.LastOrDefault() ?? LastRead;
            FirstVisible = batch.FirstOrDefault(isVisible);
            Done = size is null || batch.Count < size;
        }
    }
}
