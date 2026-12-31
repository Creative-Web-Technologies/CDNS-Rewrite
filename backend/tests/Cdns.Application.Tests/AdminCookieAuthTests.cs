using Cdns.Api.Authentication;
using Microsoft.Extensions.Caching.Memory;

namespace Cdns.Application.Tests;

public sealed class AdminCookieAuthTests
{
    [Fact]
    public void PasswordFingerprint_IsStableAndDetectsChanges()
    {
        var original = AdminCookieClaims.PasswordFingerprint("stored-password-hash");

        Assert.Equal(original, AdminCookieClaims.PasswordFingerprint("stored-password-hash"));
        Assert.True(AdminCookieClaims.PasswordFingerprintMatches("stored-password-hash", original));
        Assert.False(AdminCookieClaims.PasswordFingerprintMatches("changed-password-hash", original));
    }

    [Fact]
    public void AbsoluteLifetime_RejectsEightHourExpiry()
    {
        var now = DateTimeOffset.Parse("2026-12-08T12:00:00Z");
        var loginAt = now.AddHours(-8).ToUnixTimeSeconds();

        Assert.False(AdminCookieClaims.IsWithinAbsoluteLifetime(loginAt, now));
        Assert.True(AdminCookieClaims.IsWithinAbsoluteLifetime(loginAt + 1, now));
    }

    [Fact]
    public void LogoutBlockList_BlocksUntilExpiry()
    {
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var blockList = new AdminSessionBlockList(cache);
        var now = DateTimeOffset.UtcNow;

        blockList.Block("session-123", now.AddMinutes(5));

        Assert.True(blockList.IsBlocked("session-123"));
        Assert.False(blockList.IsBlocked("another-session"));
    }
}
