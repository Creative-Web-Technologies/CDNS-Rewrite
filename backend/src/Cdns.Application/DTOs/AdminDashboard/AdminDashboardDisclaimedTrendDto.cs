namespace Cdns.Application.Dtos.AdminDashboard;

public sealed record AdminDashboardDisclaimedTrendDto
{
    public string Month { get; init; } = string.Empty;
    public int Count { get; init; }
}
