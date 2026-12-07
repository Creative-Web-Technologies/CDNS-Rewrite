namespace Cdns.Application.Dtos.AdminDashboard;

public sealed record AdminDashboardSubscriptionStatusDto
{
    public int Pending { get; init; }
    public int Active { get; init; }
    public int Expired { get; init; }
}
