using Cdns.Application.Feature.Support;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Cdns.Api.Controllers;

// Portal-neutral guided-help. Returns the Q&A tree plus the support phone from
// config — legacy used the configured SupportEmails solely for ticket routing
// (not displayed to users), and ticket creation is intentionally excluded here.
// Served under both portal prefixes so each portal's pages call /api/{portal}/…;
// SupportService picks the member/master tree from the current user's type.
[ApiController]
[Route("api/member/support")]
[Route("api/company/support")]
[Authorize(Policy = "MemberOrMaster")]
public sealed class MemberSupportController : ControllerBase
{
    private readonly ISupportService _support;
    private readonly IConfiguration _configuration;

    public MemberSupportController(ISupportService support, IConfiguration configuration)
    {
        _support = support;
        _configuration = configuration;
    }

    // GET /api/member/support
    [HttpGet]
    public IActionResult GetSupport() => Ok(new
    {
        tree = _support.GetSupportTree(),
        phone = _configuration["Cdns:Support:Phone"],
    });
}
