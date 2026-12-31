using System.Security.Cryptography;
using Cdns.Application.Email;
using Cdns.Application.Feature.EmployeeAccounts;
using Cdns.Application.Security;
using Cdns.Domain.Entities.AdminPortal;
using Cdns.Domain.Entities.SystemInfrastructureAuditing;
using Cdns.Infrastructure.Email;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Cdns.Infrastructure.Services.Auth;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Cdns.Infrastructure.Services.AdminPortal;

public sealed class EmployeeAccountService : IEmployeeAccountService
{
    private readonly CdnsDbContext _db;
    private readonly IMailService _mail;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IDataProtector _activationKeyProtector;
    private readonly OtpChallengeStore _otp;
    private readonly ILogger<EmployeeAccountService> _logger;
    private readonly string? _applicationUrl;

    public EmployeeAccountService(
        CdnsDbContext db,
        IMailService mail,
        IPasswordHasher passwordHasher,
        IDataProtectionProvider dataProtectionProvider,
        OtpChallengeStore otp,
        IConfiguration configuration,
        IHostEnvironment environment,
        ILogger<EmployeeAccountService> logger)
    {
        _db = db;
        _mail = mail;
        _passwordHasher = passwordHasher;
        _activationKeyProtector = dataProtectionProvider.CreateProtector(
            "Cdns.AdminPortal.EmployeeActivation.v1");
        _otp = otp;
        var configuredApplicationUrl = configuration["Frontend:BaseUrl"];
        if (string.IsNullOrWhiteSpace(configuredApplicationUrl) && environment.IsDevelopment())
            configuredApplicationUrl = "http://localhost:5173";
        if (Uri.TryCreate(configuredApplicationUrl, UriKind.Absolute, out var applicationUri)
            && applicationUri.Scheme is "http" or "https")
        {
            _applicationUrl = applicationUri.GetLeftPart(UriPartial.Path).TrimEnd('/');
        }
        _logger = logger;
    }

    public async Task<EmployeeAccountActionResult> CreateUserAsync(
        long employeeId,
        long createdByEmployeeId,
        CancellationToken ct = default)
    {
        var employee = await _db.Employees
            .SingleOrDefaultAsync(item => item.EmployeeId == employeeId && !item.IsDeleted, ct);
        if (employee is null)
            return EmployeeAccountActionResult.Failed(
                "EmployeeNotFound", "Employee not found", "The employee could not be found.");

        if (await _db.User.AnyAsync(item => item.EmployeeId == employeeId, ct))
            return EmployeeAccountActionResult.Failed(
                "UserAlreadyExists", "User account already exists", "This employee already has a user account.");

        if (!HasValidEmail(employee.Email))
            return EmployeeAccountActionResult.Failed(
                "EmployeeEmailInvalid", "Valid email address required", "Add a valid email address to the employee before creating a user account.");

        var userName = employee.Email!.Trim().ToLowerInvariant();
        if (userName.Length > 200)
            return EmployeeAccountActionResult.Failed(
                "InvalidUserName", "Invalid email address", "The employee email address is too long to use as a user name.");

        if (await _db.User.AnyAsync(item => item.UserName == userName, ct))
            return EmployeeAccountActionResult.Failed(
                "UserNameAlreadyExists", "User name already exists", "Another user account already uses this employee email address.");

        if (_applicationUrl is null)
            return ApplicationUrlNotConfigured();

        var now = DateTimeOffset.UtcNow;
        var challengeKey = AuthCacheKeys.EmployeeActivation(employeeId);
        var user = new User
        {
            EmployeeId = employeeId,
            Employee = employee,
            UserName = userName,
            CreatedAt = now,
            ActivationCode = _otp.Issue(challengeKey),
            LastOtpGeneratedAt = now,
            IsActive = false,
            IsSuspended = false
        };

        _db.User.Add(user);
        AddAuditEntry(createdByEmployeeId, "Created employee user account");
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            _otp.Revoke(challengeKey);
            _logger.LogWarning(ex, "Could not create an account for employee {EmployeeId}.", employeeId);
            return EmployeeAccountActionResult.Failed(
                "UserCreationFailed", "User account could not be created", "The user account could not be created. Please try again.");
        }

        var createdUser = await _db.User
            .Include(item => item.Employee)
            .AsNoTracking()
            .SingleAsync(item => item.EmployeeId == employeeId, ct);

        var result = await SendAsync(
            EmployeeAccountEmailTemplates.NewRegistration(
                createdUser,
                BuildActivationKey(employeeId),
                _applicationUrl),
            "User account created",
            "The user account was created and the activation email was sent.",
            "The user account was created, but no activation email was sent because SMTP is disabled in configuration.",
            ct);
        if (result.AlertType != "success")
            _otp.Revoke(challengeKey);
        return result;
    }

    public async Task<EmployeeAccountActionResult> SendPasswordResetAsync(
        long employeeId,
        long requestedByEmployeeId,
        CancellationToken ct = default)
    {
        var user = await _db.User
            .Include(item => item.Employee)
            .SingleOrDefaultAsync(item => item.EmployeeId == employeeId, ct);
        if (user is null || user.Employee.IsDeleted)
            return EmployeeAccountActionResult.Failed(
                user is null ? "UserNotFound" : "EmployeeNotFound",
                "User account not found",
                "The employee does not have an available user account.");

        if (_applicationUrl is null)
            return ApplicationUrlNotConfigured();

        if (!HasValidEmail(user.Employee.Email))
            return EmployeeAccountActionResult.Failed(
                "EmployeeEmailInvalid", "Valid email address required", "The employee does not have a valid email address.");

        var challengeKey = AuthCacheKeys.EmployeePasswordReset(employeeId);
        user.ActivationCode = _otp.Issue(challengeKey);
        user.LastOtpGeneratedAt = DateTimeOffset.UtcNow;
        AddAuditEntry(requestedByEmployeeId, "Requested employee password reset");
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            _otp.Revoke(challengeKey);
            _logger.LogWarning(ex, "Could not update the activation code for employee {EmployeeId}.", employeeId);
            return EmployeeAccountActionResult.Failed(
                "UserUpdateFailed", "Password reset could not be started", "The activation code could not be updated. Please try again.");
        }

        await _db.Entry(user).ReloadAsync(ct);
        await _db.Entry(user).Reference(item => item.Employee).LoadAsync(ct);

        var result = await SendAsync(
            EmployeeAccountEmailTemplates.PasswordRecovery(
                user,
                BuildActivationKey(employeeId),
                _applicationUrl),
            "Password reset email sent",
            "The password reset email was sent.",
            "The activation code was updated, but no password reset email was sent because SMTP is disabled in configuration.",
            ct);
        if (result.AlertType != "success")
            _otp.Revoke(challengeKey);
        return result;
    }

    public async Task<EmployeeAccountActionResult> ResendActivationEmailAsync(
        long employeeId,
        long requestedByEmployeeId,
        CancellationToken ct = default)
    {
        _logger.LogInformation(
            "Activation email resend requested by employee {ActorEmployeeId} for employee {EmployeeId}.",
            requestedByEmployeeId,
            employeeId);

        var user = await _db.User
            .Include(item => item.Employee)
            .SingleOrDefaultAsync(item => item.EmployeeId == employeeId, ct);
        if (user is null || user.Employee.IsDeleted)
            return EmployeeAccountActionResult.Failed(
                user is null ? "UserNotFound" : "EmployeeNotFound",
                "Failed to send activation email",
                "Failed to send the activation email.");

        if (user.IsActive)
            return EmployeeAccountActionResult.Failed(
                "UserAlreadyActivated",
                "Account is already active",
                "The employee account has already been activated.");

        if (_applicationUrl is null)
            return ApplicationUrlNotConfigured();

        if (!HasValidEmail(user.Employee.Email))
            return EmployeeAccountActionResult.Failed(
                "EmployeeEmailInvalid", "Valid email address required", "The employee does not have a valid email address.");

        var challengeKey = AuthCacheKeys.EmployeeActivation(employeeId);
        user.ActivationCode = _otp.Issue(challengeKey);
        user.LastOtpGeneratedAt = DateTimeOffset.UtcNow;
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            _otp.Revoke(challengeKey);
            _logger.LogWarning(ex, "Could not refresh the activation code for employee {EmployeeId}.", employeeId);
            return EmployeeAccountActionResult.Failed(
                "UserUpdateFailed", "Activation email could not be sent", "The activation code could not be updated. Please try again.");
        }

        var result = await SendAsync(
            EmployeeAccountEmailTemplates.NewRegistration(
                user,
                BuildActivationKey(employeeId),
                _applicationUrl),
            "Activation email resent",
            "The activation email was resent.",
            "No activation email was sent because SMTP is disabled in configuration.",
            ct);
        if (result.AlertType != "success")
            _otp.Revoke(challengeKey);
        return result;
    }

    public async Task<EmployeeAccountActionResult> ActivateUserAsync(
        string activationKey,
        string activationCode,
        string password,
        CancellationToken ct = default)
    {
        if (!PasswordPolicy.IsValid(password))
            return EmployeeAccountActionResult.Failed(
                "WeakPassword",
                "Password does not meet requirements",
                "Choose a password that meets the listed requirements.");

        long employeeId;
        try
        {
            var value = _activationKeyProtector.Unprotect(activationKey);
            const string prefix = "employeeid=";
            if (!value.StartsWith(prefix, StringComparison.Ordinal)
                || !long.TryParse(value.AsSpan(prefix.Length), out employeeId))
            {
                return InvalidActivationResult();
            }
        }
        catch (CryptographicException)
        {
            return InvalidActivationResult();
        }

        var user = await _db.User
            .Include(item => item.Employee)
            .SingleOrDefaultAsync(item => item.EmployeeId == employeeId, ct);
        if (user is null || user.Employee.IsDeleted || user.IsActive)
            return InvalidActivationResult();

        var challengeKey = AuthCacheKeys.EmployeeActivation(employeeId);
        if (_otp.Check(challengeKey, activationCode, consume: true) != OtpCheckResult.Valid
            || !int.TryParse(activationCode, out var parsedCode)
            || user.ActivationCode != parsedCode)
        {
            return InvalidActivationResult();
        }

        var (hash, salt) = _passwordHasher.HashNewPassword(password);
        user.Password = hash;
        user.PasswordSalt = salt;
        user.ActivationCode = null;
        user.LastOtpGeneratedAt = null;
        user.IsActive = true;
        user.IsSuspended = false;
        user.SuspendedAt = null;

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            _logger.LogWarning(ex, "Could not activate employee account {EmployeeId}.", employeeId);
            return EmployeeAccountActionResult.Failed(
                "ActivationFailed",
                "Account activation failed",
                "The account could not be activated. Please request a new activation email.");
        }

        return EmployeeAccountActionResult.Succeeded(
            "Account activated",
            "Your account is active. You can now sign in.");
    }

    public async Task<EmployeeAccountActionResult> ResetPasswordAsync(
        string activationKey,
        string activationCode,
        string password,
        CancellationToken ct = default)
    {
        if (!PasswordPolicy.IsValid(password))
            return EmployeeAccountActionResult.Failed(
                "WeakPassword",
                "Password does not meet requirements",
                "Choose a password that meets the listed requirements.");

        if (!TryGetEmployeeId(activationKey, out var employeeId))
            return InvalidPasswordResetResult();

        var user = await _db.User
            .Include(item => item.Employee)
            .SingleOrDefaultAsync(item => item.EmployeeId == employeeId, ct);
        if (user is null || user.Employee.IsDeleted || !user.IsActive || user.IsSuspended)
            return InvalidPasswordResetResult();

        var challengeKey = AuthCacheKeys.EmployeePasswordReset(employeeId);
        if (_otp.Check(challengeKey, activationCode, consume: true) != OtpCheckResult.Valid
            || !int.TryParse(activationCode, out var parsedCode)
            || user.ActivationCode != parsedCode)
        {
            return InvalidPasswordResetResult();
        }

        var (hash, salt) = _passwordHasher.HashNewPassword(password);
        user.Password = hash;
        user.PasswordSalt = salt;
        user.ActivationCode = null;
        user.LastOtpGeneratedAt = null;
        AddAuditEntry(employeeId, "Completed employee password reset");

        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            _logger.LogWarning(ex, "Could not reset the password for employee {EmployeeId}.", employeeId);
            return EmployeeAccountActionResult.Failed(
                "PasswordResetFailed",
                "Password reset failed",
                "The password could not be reset. Ask an administrator to send a new reset email.");
        }

        return EmployeeAccountActionResult.Succeeded(
            "Password reset complete",
            "Your password has been updated. You can now sign in.");
    }

    private async Task<EmployeeAccountActionResult> SendAsync(
        EmailMessage message,
        string successTitle,
        string successMessage,
        string disabledMessage,
        CancellationToken ct)
    {
        var result = await _mail.SendEmailAsync(message, ct);
        if (result.Status == MailSendStatus.SkippedDisabled)
            return EmployeeAccountActionResult.Warning(
                "EmailSkippedDisabled",
                "Email not sent",
                disabledMessage);

        if (result.Status == MailSendStatus.Failed)
            return EmployeeAccountActionResult.Failed(
                "EmailDeliveryFailed",
                "Email could not be sent",
                "The email could not be sent. Check SMTP configuration and try again.");

        return EmployeeAccountActionResult.Succeeded(successTitle, successMessage);
    }

    private string BuildActivationKey(long employeeId) =>
        _activationKeyProtector.Protect(
            $"employeeid={employeeId.ToString(System.Globalization.CultureInfo.InvariantCulture)}");

    private static bool HasValidEmail(string? email) =>
        MailService.TryParseAddress(email, out _);

    private bool TryGetEmployeeId(string activationKey, out long employeeId)
    {
        employeeId = 0;
        try
        {
            var value = _activationKeyProtector.Unprotect(activationKey);
            const string prefix = "employeeid=";
            return value.StartsWith(prefix, StringComparison.Ordinal)
                && long.TryParse(value.AsSpan(prefix.Length), out employeeId);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static EmployeeAccountActionResult ApplicationUrlNotConfigured() =>
        EmployeeAccountActionResult.Failed(
            "ApplicationUrlNotConfigured",
            "Email link could not be created",
            "Set Frontend:BaseUrl to the public frontend URL before sending account emails.");

    private static EmployeeAccountActionResult InvalidActivationResult() =>
        EmployeeAccountActionResult.Failed(
            "InvalidActivationCode",
            "Activation link or code is invalid",
            "The activation link or code is invalid or expired. Request a new activation email and try again.");

    private static EmployeeAccountActionResult InvalidPasswordResetResult() =>
        EmployeeAccountActionResult.Failed(
            "InvalidPasswordResetCode",
            "Reset link or code is invalid",
            "The reset link or code is invalid or expired. Ask an administrator to send a new reset email.");

    private void AddAuditEntry(long employeeId, string activity)
    {
        _db.SystemActivityLogs.Add(new SystemActivityLog
        {
            Activity = activity,
            LogDateTime = DateTimeOffset.UtcNow,
            EmployeeId = employeeId
        });
    }
}
