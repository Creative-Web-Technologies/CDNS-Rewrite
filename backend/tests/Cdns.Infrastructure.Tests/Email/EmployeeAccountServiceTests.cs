using Cdns.Domain.Entities.AdminPortal;
using Cdns.Application.Email;
using Cdns.Infrastructure.Services.AdminPortal;
using Cdns.Infrastructure.Security;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cdns.Infrastructure.Tests.Email;

public sealed class EmployeeAccountServiceTests
{
    [Fact]
    public async Task CreateUser_CreatesPendingAccountAndAuditsTheActor()
    {
        await using var db = TestHelpers.CreateDb(nameof(CreateUser_CreatesPendingAccountAndAuditsTheActor));
        var actor = new Employee { EmployeeId = 1, FirstName = "Admin", LastName = "User", Email = "admin@example.test" };
        var employee = new Employee { EmployeeId = 2, FirstName = "New", LastName = "Employee", Email = "NEW@example.test" };
        db.Employees.AddRange(actor, employee);
        await db.SaveChangesAsync();
        var mail = new FakeMailService(true);
        var service = NewService(db, mail);

        var result = await service.CreateUserAsync(employee.EmployeeId, actor.EmployeeId);

        var user = await db.User.FindAsync(employee.EmployeeId);
        Assert.True(result.Success);
        Assert.Equal("success", result.AlertType);
        Assert.NotNull(user);
        Assert.Equal("new@example.test", user.UserName);
        Assert.InRange(user.ActivationCode!.Value, 100_000, 999_999);
        Assert.False(user.IsActive);
        Assert.False(user.IsSuspended);
        Assert.Equal(TimeSpan.Zero, user.CreatedAt.Offset);
        Assert.Equal(actor.EmployeeId, db.SystemActivityLogs.Single().EmployeeId);
        Assert.Single(mail.Sent);
        Assert.Equal("Welcome! Activate Your Account with Your OTP", mail.Sent[0].Subject);
        Assert.Contains("Dear New Employee", mail.Sent[0].HtmlBody);
        Assert.Contains("http://localhost:5173/AdminPortalLogin/ActivateLogin/", mail.Sent[0].HtmlBody);
        Assert.Contains("Click Activate Account", mail.Sent[0].HtmlBody);

        var activationKey = GetActivationKey(mail.Sent[0].HtmlBody);
        var invalidActivation = await service.ActivateUserAsync(
            activationKey,
            "000000",
            "Strong!Pass123");
        Assert.False(invalidActivation.Success);
        Assert.False(user.IsActive);

        var activation = await service.ActivateUserAsync(
            activationKey,
            user.ActivationCode!.Value.ToString("D6"),
            "Strong!Pass123");

        Assert.True(activation.Success);
        Assert.True(user.IsActive);
        Assert.Null(user.ActivationCode);
        Assert.True(new Pbkdf2PasswordHasher().Verify("Strong!Pass123", user.Password!, user.PasswordSalt!));
    }

    [Fact]
    public async Task CreateUser_RejectsAnExistingAccount()
    {
        await using var db = TestHelpers.CreateDb(nameof(CreateUser_RejectsAnExistingAccount));
        var employee = new Employee { EmployeeId = 2, FirstName = "Employee", Email = "employee@example.test" };
        db.Employees.Add(employee);
        db.User.Add(new User { EmployeeId = employee.EmployeeId, Employee = employee, UserName = employee.Email!, IsActive = false });
        await db.SaveChangesAsync();
        var mail = new FakeMailService(true);

        var result = await NewService(db, mail).CreateUserAsync(employee.EmployeeId, employee.EmployeeId);

        Assert.False(result.Success);
        Assert.Equal("UserAlreadyExists", result.Code);
        Assert.Empty(mail.Sent);
    }

    [Fact]
    public async Task CreateUser_WhenEmailCannotBeSent_ReturnsStructuredFailureAfterSavingAccount()
    {
        await using var db = TestHelpers.CreateDb(nameof(CreateUser_WhenEmailCannotBeSent_ReturnsStructuredFailureAfterSavingAccount));
        var actor = new Employee { EmployeeId = 1, FirstName = "Admin", Email = "admin@example.test" };
        var employee = new Employee { EmployeeId = 2, FirstName = "Pending", Email = "pending@example.test" };
        db.Employees.AddRange(actor, employee);
        await db.SaveChangesAsync();
        var mail = new FakeMailService(false);

        var result = await NewService(db, mail).CreateUserAsync(employee.EmployeeId, actor.EmployeeId);

        Assert.False(result.Success);
        Assert.Equal("EmailDeliveryFailed", result.Code);
        Assert.Equal("error", result.AlertType);
        Assert.NotNull(await db.User.FindAsync(employee.EmployeeId));
    }

    [Fact]
    public async Task CreateUser_WhenEmailIsSkipped_ReturnsWarningInsteadOfDeliverySuccess()
    {
        await using var db = TestHelpers.CreateDb(nameof(CreateUser_WhenEmailIsSkipped_ReturnsWarningInsteadOfDeliverySuccess));
        var employee = new Employee { EmployeeId = 2, FirstName = "Pending", Email = "pending@example.test" };
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        var mail = new FakeMailService(MailSendResult.Skipped());

        var result = await NewService(db, mail).CreateUserAsync(employee.EmployeeId, 1);

        Assert.True(result.Success);
        Assert.Equal("warning", result.AlertType);
        Assert.Equal("EmailSkippedDisabled", result.Code);
        Assert.Contains("SMTP is disabled in configuration", result.Message);
        Assert.NotNull(await db.User.FindAsync(employee.EmployeeId));
    }

    [Fact]
    public async Task SendPasswordReset_UpdatesOtpAndSendsPasswordSetupLink()
    {
        await using var db = TestHelpers.CreateDb(nameof(SendPasswordReset_UpdatesOtpAndSendsPasswordSetupLink));
        var actor = new Employee { EmployeeId = 1, FirstName = "Admin", Email = "admin@example.test" };
        var employee = new Employee { EmployeeId = 2, FirstName = "Reset", LastName = "User", Email = "reset@example.test" };
        db.Employees.AddRange(actor, employee);
        db.User.Add(new User
        {
            EmployeeId = employee.EmployeeId,
            Employee = employee,
            UserName = employee.Email!,
            ActivationCode = 123456,
            IsActive = true,
            Password = "old-password-hash",
            PasswordSalt = "old-password-salt"
        });
        await db.SaveChangesAsync();
        var mail = new FakeMailService(true);
        var service = NewService(db, mail);

        var result = await service.SendPasswordResetAsync(employee.EmployeeId, actor.EmployeeId);

        Assert.True(result.Success);
        var user = await db.User.FindAsync(employee.EmployeeId);
        Assert.InRange(user!.ActivationCode!.Value, 100_000, 999_999);
        Assert.NotNull(user.LastOtpGeneratedAt);
        Assert.Contains($"Your OTP : {user.ActivationCode.Value:D6}", mail.Sent.Single().HtmlBody);
        Assert.Contains("/AdminPortalLogin/PasswordSetup/", mail.Sent.Single().HtmlBody);
        Assert.Equal(actor.EmployeeId, db.SystemActivityLogs.Single().EmployeeId);

        var resetKey = GetPasswordResetKey(mail.Sent.Single().HtmlBody);
        var rejected = await service.ResetPasswordAsync(resetKey, "000000", "New!Password123");
        Assert.False(rejected.Success);
        Assert.Equal("old-password-hash", user.Password);

        var reset = await service.ResetPasswordAsync(
            resetKey,
            user.ActivationCode.Value.ToString("D6"),
            "New!Password123");

        Assert.True(reset.Success);
        Assert.True(user.IsActive);
        Assert.Null(user.ActivationCode);
        Assert.True(new Pbkdf2PasswordHasher().Verify(
            "New!Password123",
            user.Password!,
            user.PasswordSalt!));
        Assert.Equal(2, db.SystemActivityLogs.Count());
    }

    [Fact]
    public async Task SendPasswordReset_WhenEmailFails_DoesNotAllowReset()
    {
        await using var db = TestHelpers.CreateDb(nameof(SendPasswordReset_WhenEmailFails_DoesNotAllowReset));
        var employee = new Employee { EmployeeId = 2, FirstName = "Reset", Email = "reset@example.test" };
        db.Employees.Add(employee);
        db.User.Add(new User
        {
            EmployeeId = employee.EmployeeId,
            Employee = employee,
            UserName = employee.Email!,
            IsActive = true,
            Password = "existing-hash",
            PasswordSalt = "existing-salt"
        });
        await db.SaveChangesAsync();
        var mail = new FakeMailService(false);
        var service = NewService(db, mail);

        var sendResult = await service.SendPasswordResetAsync(employee.EmployeeId, 1);
        var user = await db.User.FindAsync(employee.EmployeeId);
        var resetResult = await service.ResetPasswordAsync(
            GetPasswordResetKey(mail.Sent.Single().HtmlBody),
            user!.ActivationCode!.Value.ToString("D6"),
            "New!Password123");

        Assert.False(sendResult.Success);
        Assert.False(resetResult.Success);
        Assert.Equal("existing-hash", user.Password);
    }

    [Fact]
    public async Task ResendActivationEmail_RefreshesActivationCodeAndSendsIt()
    {
        await using var db = TestHelpers.CreateDb(nameof(ResendActivationEmail_RefreshesActivationCodeAndSendsIt));
        var employee = new Employee { EmployeeId = 2, FirstName = "Pending", LastName = "User", Email = "pending@example.test" };
        db.Employees.Add(employee);
        db.User.Add(new User
        {
            EmployeeId = employee.EmployeeId,
            Employee = employee,
            UserName = employee.Email!,
            ActivationCode = 321654,
            IsActive = false,
            IsSuspended = false
        });
        await db.SaveChangesAsync();
        var mail = new FakeMailService(true);

        var result = await NewService(db, mail).ResendActivationEmailAsync(employee.EmployeeId, 1);

        Assert.True(result.Success);
        var after = (await db.User.AsNoTracking().SingleAsync()).ActivationCode;
        Assert.NotNull((await db.User.AsNoTracking().SingleAsync()).LastOtpGeneratedAt);
        Assert.Empty(db.SystemActivityLogs);
        Assert.False(db.ChangeTracker.HasChanges());
        Assert.Contains("Welcome! Activate Your Account with Your OTP", mail.Sent.Single().Subject);
        Assert.Contains("/AdminPortalLogin/ActivateLogin/", mail.Sent.Single().HtmlBody);
        Assert.Contains($"Your OTP : {after!.Value:D6}", mail.Sent.Single().HtmlBody);
    }

    [Fact]
    public async Task ResendActivationEmail_WhenEmailIsSkipped_ReturnsWarning()
    {
        await using var db = TestHelpers.CreateDb(nameof(ResendActivationEmail_WhenEmailIsSkipped_ReturnsWarning));
        var employee = new Employee { EmployeeId = 2, FirstName = "Pending", Email = "pending@example.test" };
        db.Employees.Add(employee);
        db.User.Add(new User
        {
            EmployeeId = employee.EmployeeId,
            Employee = employee,
            UserName = employee.Email!,
            ActivationCode = 321654,
            IsActive = false,
            IsSuspended = false
        });
        await db.SaveChangesAsync();
        var mail = new FakeMailService(MailSendResult.Skipped());

        var result = await NewService(db, mail).ResendActivationEmailAsync(employee.EmployeeId, 1);

        Assert.True(result.Success);
        Assert.Equal("warning", result.AlertType);
        Assert.Equal("EmailSkippedDisabled", result.Code);
        Assert.Contains("SMTP is disabled in configuration", result.Message);
        Assert.Empty(db.SystemActivityLogs);
        Assert.False(db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task AccountActions_ReturnConsistentNotFoundResult()
    {
        await using var db = TestHelpers.CreateDb(nameof(AccountActions_ReturnConsistentNotFoundResult));
        var mail = new FakeMailService(true);
        var service = NewService(db, mail);

        var createResult = await service.CreateUserAsync(999, 1);
        var resetResult = await service.SendPasswordResetAsync(999, 1);
        var resendResult = await service.ResendActivationEmailAsync(999, 1);

        Assert.False(createResult.Success);
        Assert.Equal("EmployeeNotFound", createResult.Code);
        Assert.Equal("error", createResult.AlertType);
        Assert.False(resetResult.Success);
        Assert.Equal("UserNotFound", resetResult.Code);
        Assert.False(resendResult.Success);
        Assert.Equal("UserNotFound", resendResult.Code);
        Assert.Equal("Failed to send the activation email.", resendResult.Message);
        Assert.Empty(mail.Sent);
    }

    private static EmployeeAccountService NewService(
        Cdns.Infrastructure.Persistence.CdnsDbContext db,
        FakeMailService mail)
    {
        var configuration = new ConfigurationBuilder().Build();
        return new EmployeeAccountService(
            db,
            mail,
            new Pbkdf2PasswordHasher(),
            new EphemeralDataProtectionProvider(),
            new OtpChallengeStore(new MemoryCache(new MemoryCacheOptions()), TimeProvider.System),
            configuration,
            new TestEnvironment("Development"),
            NullLogger<EmployeeAccountService>.Instance);
    }

    private static string GetActivationKey(string html)
    {
        const string prefix = "http://localhost:5173/AdminPortalLogin/ActivateLogin/";
        var start = html.IndexOf(prefix, StringComparison.Ordinal) + prefix.Length;
        var end = html.IndexOf('"', start);
        return Uri.UnescapeDataString(html[start..end]);
    }

    private static string GetPasswordResetKey(string html)
    {
        const string prefix = "http://localhost:5173/AdminPortalLogin/PasswordSetup/";
        var start = html.IndexOf(prefix, StringComparison.Ordinal) + prefix.Length;
        var end = html.IndexOf('"', start);
        return Uri.UnescapeDataString(html[start..end]);
    }
}
