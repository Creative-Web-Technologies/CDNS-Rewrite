using System.ComponentModel.DataAnnotations;
using Cdns.Application.Feature.EmployeeAccounts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Cdns.Api.Controllers;

[ApiController]
[AllowAnonymous]
[Route("api/auth/employee-activation")]
public sealed class EmployeeActivationController(
    IEmployeeAccountService employeeAccountService) : ControllerBase
{
    [HttpPost("complete")]
    public async Task<IActionResult> Complete(
        [FromBody] EmployeeActivationRequest request,
        CancellationToken ct)
    {
        var result = await employeeAccountService.ActivateUserAsync(
            request.ActivationKey,
            request.ActivationCode,
            request.Password,
            ct);
        if (result.Success)
            return Ok(result);

        return result.Code switch
        {
            "ActivationFailed" => StatusCode(StatusCodes.Status500InternalServerError, result),
            _ => BadRequest(result)
        };
    }

    [HttpPost("complete-password-reset")]
    public async Task<IActionResult> CompletePasswordReset(
        [FromBody] EmployeeActivationRequest request,
        CancellationToken ct)
    {
        var result = await employeeAccountService.ResetPasswordAsync(
            request.ActivationKey,
            request.ActivationCode,
            request.Password,
            ct);
        if (result.Success)
            return Ok(result);

        return result.Code == "PasswordResetFailed"
            ? StatusCode(StatusCodes.Status500InternalServerError, result)
            : BadRequest(result);
    }
}

public sealed class EmployeeActivationRequest
{
    [Required]
    public string ActivationKey { get; init; } = string.Empty;

    [Required]
    [RegularExpression(@"^\d{6}$")]
    public string ActivationCode { get; init; } = string.Empty;

    [Required]
    [StringLength(128, MinimumLength = 8)]
    public string Password { get; init; } = string.Empty;
}
