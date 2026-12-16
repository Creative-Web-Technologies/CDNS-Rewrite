using Cdns.Application.Feature.Members;
using Cdns.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Cdns.Api.Controllers;

/// <summary>
/// Master-only, read-only view of members connected to the Master's companies.
/// Members outside those companies (or Masters, or deleted members) return 404.
/// Activity and logins return 404 for members without a subscription under those companies.
/// </summary>
[ApiController]
[Route("api/master/members")]
[Authorize(Policy = "MasterOnly")]
public class MasterMembersController : ControllerBase
{
    private readonly IMasterMemberService _members;

    public MasterMembersController(IMasterMemberService members)
    {
        _members = members;
    }

    // GET /api/master/members?search=&status=&page=&pageSize=
    [HttpGet]
    public async Task<IActionResult> GetMembers(
        [FromQuery] string? search,
        [FromQuery] MemberStatusFilter? status,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
        => Ok(await _members.GetMembersAsync(search, status, page, pageSize, ct));

    // GET /api/master/members/{memberId}
    [HttpGet("{memberId:long}")]
    public async Task<IActionResult> GetMember(long memberId, CancellationToken ct = default)
    {
        var member = await _members.GetMemberAsync(memberId, ct);
        return member is null ? NotFound() : Ok(member);
    }

    // GET /api/master/members/{memberId}/subscriptions?page=&pageSize=
    [HttpGet("{memberId:long}/subscriptions")]
    public async Task<IActionResult> GetSubscriptions(
        long memberId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var result = await _members.GetSubscriptionsAsync(memberId, page, pageSize, ct);
        return result is null ? NotFound() : Ok(result);
    }

    // GET /api/master/members/{memberId}/logins?page=&pageSize=   (pageSize 10, 25 or 50)
    [HttpGet("{memberId:long}/logins")]
    public async Task<IActionResult> GetLogins(
        long memberId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 10,
        CancellationToken ct = default)
    {
        var result = await _members.GetLoginsAsync(memberId, page, pageSize, ct);
        return result is null ? NotFound() : Ok(result);
    }

    // GET /api/master/members/{memberId}/activity?page=&pageSize=
    [HttpGet("{memberId:long}/activity")]
    public async Task<IActionResult> GetActivity(
        long memberId,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        var result = await _members.GetActivityAsync(memberId, page, pageSize, ct);
        return result is null ? NotFound() : Ok(result);
    }
}
