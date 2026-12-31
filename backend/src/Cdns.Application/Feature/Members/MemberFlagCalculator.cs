namespace Cdns.Application.Feature.Members;

/// <summary>
/// Pure rule evaluation over event timestamps. Holds no database or clock access, so the
/// window logic can be tested directly. Callers pass timestamps; events outside the look-back
/// are ignored.
/// </summary>
public static class MemberFlagCalculator
{
    public static MemberFlagsDto Calculate(
        DateTimeOffset now,
        IEnumerable<DateTimeOffset> failedLogins,
        IEnumerable<DateTimeOffset> lockouts,
        IEnumerable<DateTimeOffset> disclaims)
    {
        var since = now - MemberActivityRules.LookBack;

        return new MemberFlagsDto(
            RepeatedFailedLogins: Evaluate(
                InLookBack(failedLogins, since, now),
                MemberActivityRules.RepeatedFailedLoginCount,
                MemberActivityRules.RepeatedFailedLoginWindow),
            AccountLockout: Evaluate(
                InLookBack(lockouts, since, now),
                MemberActivityRules.LockoutCount,
                window: null),
            ManyDisclaims: Evaluate(
                InLookBack(disclaims, since, now),
                MemberActivityRules.ManyDisclaimsCount,
                MemberActivityRules.ManyDisclaimsWindow));
    }

    /// <summary>
    /// Flags when some window holds at least <paramref name="threshold"/> events. A window is
    /// inclusive at its end: events exactly <paramref name="window"/> apart count together.
    /// With a null window, any <paramref name="threshold"/> events in the look-back flag.
    /// </summary>
    public static RuleResultDto Evaluate(IReadOnlyList<DateTimeOffset> times, int threshold, TimeSpan? window)
    {
        var sorted = times.OrderBy(t => t).ToList();
        DateTimeOffset? last = null;

        if (window is null)
        {
            if (sorted.Count >= threshold && sorted.Count > 0)
                last = sorted[^1];
        }
        else
        {
            for (var i = threshold - 1; i < sorted.Count; i++)
            {
                if (sorted[i] - sorted[i - threshold + 1] <= window.Value)
                    last = sorted[i];
            }
        }

        return new RuleResultDto(
            Flagged: last is not null,
            CountLast7Days: sorted.Count,
            LastTriggeredAt: last,
            Threshold: threshold,
            WindowMinutes: window is null ? null : (int)window.Value.TotalMinutes);
    }

    private static IReadOnlyList<DateTimeOffset> InLookBack(
        IEnumerable<DateTimeOffset> times, DateTimeOffset since, DateTimeOffset now)
        => times.Where(t => t >= since && t <= now).ToList();
}
