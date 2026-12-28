namespace Cdns.Application.Feature.EmployeeAccounts;

public interface IEmployeeAccountService
{
    Task<EmployeeAccountActionResult> CreateUserAsync(
        long employeeId,
        long createdByEmployeeId,
        CancellationToken ct = default);

    Task<EmployeeAccountActionResult> SendPasswordResetAsync(
        long employeeId,
        long requestedByEmployeeId,
        CancellationToken ct = default);

    Task<EmployeeAccountActionResult> ResendActivationEmailAsync(
        long employeeId,
        long requestedByEmployeeId,
        CancellationToken ct = default);

    Task<EmployeeAccountActionResult> ActivateUserAsync(
        string activationKey,
        string activationCode,
        string password,
        CancellationToken ct = default);

    Task<EmployeeAccountActionResult> ResetPasswordAsync(
        string activationKey,
        string activationCode,
        string password,
        CancellationToken ct = default);
}
