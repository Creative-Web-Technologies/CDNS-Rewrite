namespace Cdns.Application.Interfaces;

/// <summary>
/// Stores a member's profile image on a server folder (never under a web root)
/// and serves it back only through the authenticated profile-photo endpoint.
/// Only well-formed, member-scoped generated file names are ever read, written
/// or deleted — legacy rows holding absolute URLs are treated as "no image".
/// </summary>
public interface IProfileImageStorage
{
    /// <summary>
    /// Writes <paramref name="content"/> under a freshly generated name
    /// (<c>{memberId}_{guid}.{extension}</c>) and returns that file name.
    /// </summary>
    Task<string> SaveAsync(long memberId, byte[] content, string extension, CancellationToken ct = default);

    /// <summary>
    /// True when <paramref name="fileName"/> is a managed, well-formed name
    /// belonging to <paramref name="memberId"/> (not a legacy absolute URL).
    /// </summary>
    bool IsManaged(long memberId, string? fileName);

    /// <summary>
    /// Reads the bytes for a managed file; <c>null</c> when the name is not
    /// managed, resolves outside the configured folder, or the file is missing.
    /// </summary>
    Task<byte[]?> ReadAsync(long memberId, string? fileName, CancellationToken ct = default);

    /// <summary>Deletes a managed file; no-ops for anything else.</summary>
    void Delete(string? fileName);
}
