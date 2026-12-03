namespace Cdns.Application.Dashboard;

public sealed record SubscriptionStatusDto
{
    public int All { get; init; }
    public int Pending { get; init; }
    public int Active { get; init; }
    public int Expired { get; init; }
    public double PendingPercentage => All > 0 ? Math.Round((double)Pending / All * 100, 1) : 0;
    public double ActivePercentage => All > 0 ? Math.Round((double)Active / All * 100, 1) : 0;
    public double ExpiredPercentage => All > 0 ? Math.Round((double)Expired / All * 100, 1) : 0;
}

public sealed record MemberDetailsDto
{
    public int TotalMembers { get; init; }
    public int CompanyMembers { get; init; }
    public int OtherMembers { get; init; }
    public Dictionary<string, int> ByStatus { get; init; } = new();
}

public sealed record CusDecAcknowledgementDto
{
    public int TotalCusDecs { get; init; }
    public int AcknowledgedCusDecs { get; init; }
    public int DisclaimedCusDecs { get; init; }
    public int PendingCusDecs { get; init; }
}

public sealed record SyncStatusItemDto
{
    public string AppName { get; init; } = string.Empty;
    public DateTimeOffset? LastRunTime { get; init; }
    public bool SuccessStatus { get; init; }
    public string? ErrorText { get; init; }
}

