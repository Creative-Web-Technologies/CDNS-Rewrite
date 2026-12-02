using System.Text.RegularExpressions;
using Cdns.Application.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Cdns.Infrastructure.Services.Profile;

/// <summary>
/// Stores profile images on a configured server folder. The folder comes from
/// <c>Cdns:Storage:ProfileImagesPath</c> (default <c>uploads/profile-images</c>),
/// resolved against the content root when relative. Never under a web root.
/// Only names matching <c>{memberId}_{32-hex-guid}.{jpg|png|webp}</c> are managed,
/// and every path is re-checked to stay inside the folder before any IO.
/// </summary>
public sealed class FileSystemProfileImageStorage : IProfileImageStorage
{
    private readonly string _folder;

    public FileSystemProfileImageStorage(IConfiguration configuration, IHostEnvironment env)
    {
        var configured = configuration["Cdns:Storage:ProfileImagesPath"];
        if (string.IsNullOrWhiteSpace(configured))
            configured = "uploads/profile-images";

        _folder = Path.IsPathRooted(configured)
            ? configured
            : Path.Combine(env.ContentRootPath, configured);
    }

    private static string PatternFor(long memberId) => $@"^{memberId}_[0-9a-fA-F]{{32}}\.(jpg|png|webp)$";

    public bool IsManaged(long memberId, string? fileName) =>
        !string.IsNullOrWhiteSpace(fileName) &&
        Regex.IsMatch(fileName, PatternFor(memberId));

    public async Task<string> SaveAsync(long memberId, byte[] content, string extension, CancellationToken ct = default)
    {
        Directory.CreateDirectory(_folder);
        var fileName = $"{memberId}_{Guid.NewGuid():N}.{extension}";
        await File.WriteAllBytesAsync(ResolveInside(fileName)!, content, ct);
        return fileName;
    }

    public async Task<byte[]?> ReadAsync(long memberId, string? fileName, CancellationToken ct = default)
    {
        if (!IsManaged(memberId, fileName)) return null;
        var full = ResolveInside(fileName!);
        if (full is null || !File.Exists(full)) return null;
        return await File.ReadAllBytesAsync(full, ct);
    }

    public void Delete(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return;
        var full = ResolveInside(fileName);
        if (full is not null && File.Exists(full)) File.Delete(full);
    }

    /// <summary>
    /// Combines <paramref name="fileName"/> with the folder and confirms the
    /// resolved absolute path stays inside it; returns <c>null</c> otherwise
    /// (defence against traversal / absolute inputs such as legacy URLs).
    /// </summary>
    private string? ResolveInside(string fileName)
    {
        if (fileName.Contains('/') || fileName.Contains('\\') || fileName.Contains("..", StringComparison.Ordinal))
            return null;

        var root = Path.GetFullPath(_folder);
        var resolved = Path.GetFullPath(Path.Combine(root, fileName));
        var rootWithSep = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        return resolved.StartsWith(rootWithSep, StringComparison.Ordinal) ? resolved : null;
    }
}
