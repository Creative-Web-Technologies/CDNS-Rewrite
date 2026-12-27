using Cdns.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Cdns.Infrastructure.Services.Cusdec;

/// <summary>The words shown for one status row. Null when there is no text.</summary>
internal sealed record CusDecStatusLabel(string? Status, string? Description);

/// <summary>
/// The labels for CusDec status rows, loaded once from <c>cus_dec_status_mappings</c>.
///
/// A mapping is found by Status and Description together, ignoring capitals and outer
/// spaces. A mapping for the CusDec's office wins over the one for all offices, also when it
/// hides the row. Each CDNS label that is empty falls back to ASYCUDA's own word. A row with
/// no mapping is visible and shows ASYCUDA's words.
/// </summary>
internal sealed class CusDecStatusLabels
{
    private sealed record Mapping(string? Status, string? Description, bool IsShow);

    // Key: status, description, office (empty = all offices).
    private readonly Dictionary<(string Status, string Description, string Office), Mapping> _mappings = new();

    private CusDecStatusLabels() { }

    public static async Task<CusDecStatusLabels> LoadAsync(CdnsDbContext db, CancellationToken ct)
    {
        var rows = await db.CusDecStatusMappings
            .OrderBy(m => m.CusDecStatusMappingId)
            .Select(m => new
            {
                m.AsycudaStatus, m.AsycudaDescription, m.OfficeCode,
                m.CdnsStatus, m.CdnsDescription, m.IsShow,
            })
            .ToListAsync(ct);

        var labels = new CusDecStatusLabels();
        // The table has no unique key yet. If two mappings are the same, the highest id wins.
        foreach (var m in rows)
            labels._mappings[(Key(m.AsycudaStatus), Key(m.AsycudaDescription), Key(m.OfficeCode))] =
                new Mapping(m.CdnsStatus, m.CdnsDescription, m.IsShow);
        return labels;
    }

    /// <summary>The words to show for a status row, or null when its mapping hides it.</summary>
    public CusDecStatusLabel? Resolve(string? status, string? description, string? office)
    {
        var (s, d, o) = (Key(status), Key(description), Key(office));
        if (!_mappings.TryGetValue((s, d, o), out var mapping))
            _mappings.TryGetValue((s, d, string.Empty), out mapping);

        if (mapping is { IsShow: false }) return null;
        return new CusDecStatusLabel(
            Text(mapping?.Status) ?? Text(status),
            Text(mapping?.Description) ?? Text(description));
    }

    // Same as lower(btrim(value)) in PostgreSQL, and as ContainerStatusResolver.
    private static string Key(string? value) => value?.Trim(' ').ToLowerInvariant() ?? string.Empty;

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
