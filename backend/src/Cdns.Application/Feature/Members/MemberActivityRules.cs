namespace Cdns.Application.Feature.Members;

/// <summary>
/// The only place the unusual-activity thresholds are defined. Every window is measured
/// back from "now" over <see cref="LookBack"/>.
/// </summary>
public static class MemberActivityRules
{
    /// <summary>Look-back for every rule and for the 7-day counts returned with each flag.</summary>
    public static readonly TimeSpan LookBack = TimeSpan.FromDays(7);

    /// <summary>R1: flagged when any window of this length holds at least <see cref="RepeatedFailedLoginCount"/> failed logins.</summary>
    public const int RepeatedFailedLoginCount = 3;
    public static readonly TimeSpan RepeatedFailedLoginWindow = TimeSpan.FromMinutes(15);

    /// <summary>R2: flagged on any lockout inside the look-back.</summary>
    public const int LockoutCount = 1;

    /// <summary>R5: flagged when any window of this length holds at least <see cref="ManyDisclaimsCount"/> disclaims by one member (this company's CusDecs only).</summary>
    public const int ManyDisclaimsCount = 5;
    public static readonly TimeSpan ManyDisclaimsWindow = TimeSpan.FromMinutes(60);
}
