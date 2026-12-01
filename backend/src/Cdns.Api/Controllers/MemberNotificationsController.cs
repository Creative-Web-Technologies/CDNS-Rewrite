using Cdns.Application.Feature.Notifications;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Cdns.Api.Controllers;

// Portal-neutral: MemberOrMaster policy, scoped to the current user by the service.
// Served under both portal prefixes so each portal's pages call /api/{portal}/…;
// the service scopes by the current user regardless of which prefix was used.
[ApiController]
[Route("api/member/notifications")]
[Route("api/company/notifications")]
[Authorize(Policy = "MemberOrMaster")]
public sealed class MemberNotificationsController : ControllerBase
{
    private readonly INotificationService _notifications;

    public MemberNotificationsController(INotificationService notifications)
        => _notifications = notifications;

    // GET /api/member/notifications?page=1&pageSize=20
    [HttpGet]
    public async Task<IActionResult> GetNotifications(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
        => Ok(await _notifications.GetNotificationsAsync(page, pageSize, ct));

    // POST /api/member/notifications/mark-all-read
    [HttpPost("mark-all-read")]
    public async Task<IActionResult> MarkAllRead(CancellationToken ct)
        => Ok(new { unread = await _notifications.MarkAllReadAsync(ct) });
}
