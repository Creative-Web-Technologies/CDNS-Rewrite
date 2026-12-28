using Cdns.Application.Auth;
using Cdns.Application.Email;
using Cdns.Application.Features.Signup;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Entities.MemberSignupTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Cdns.Infrastructure.Services;
using Cdns.Infrastructure.Tests.Email;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Cdns.Infrastructure.Tests.Auth;

/// <summary>
/// Login and password reset resolved from the registrations the API uses (AddInfrastructure), on
/// PostgreSQL, with a new scope per request. Only the mail service is replaced. Runs under the same
/// conditions as <see cref="LoginLockoutStorePostgresTests"/>.
/// </summary>
[Collection(ClaimPostgresCollection.Name)]
public class AuthRegisteredServicesPostgresTests
{
    private const long MemberId = 1;
    private const string Stored = "existing-member@test";
    private const string Right = "Correct#Pass1";
    private const string NewPassword = "NewPass#123";

    [ClaimPostgresTheory]
    [InlineData("existing-member@test")]
    [InlineData("existing-member@test ")]
    [InlineData("  existing-member@test")]
    [InlineData("\texisting-member@test\u00A0")]
    [InlineData("Existing-Member@TEST ")]
    public async Task Login_WrongPasswords_AreCountedRecordedAndLocked_HoweverTheUserNameIsTyped(string typed)
    {
        await using var db = await SeedAsync();
        await using var app = Services(new FakeMailService(result: true));

        for (var i = 1; i <= LoginLockoutPolicy.MaxFailedAttempts; i++)
        {
            Assert.IsType<LoginResult.InvalidCredentials>(await LoginAsync(app, typed, "wrong"));
            Assert.Equal(i, await db.MemberUsers.Select(u => u.PasswordAttemptsUsed).SingleAsync());
            Assert.Equal(i, await db.MemberActivityLogs.CountAsync(r => r.Activity == "LoginFailed"));
        }

        Assert.IsType<LoginResult.AccountLocked>(await LoginAsync(app, typed, Right));
        Assert.Equal(1, await db.MemberActivityLogs.CountAsync(r => r.Activity == "AccountLocked"));
    }

    [ClaimPostgresTheory]
    [InlineData("existing-member@test")]
    [InlineData(" existing-member@test ")]
    [InlineData("\tExisting-Member@TEST\u00A0")]
    public async Task PasswordReset_SendsTheCode_UnlocksAndChangesThePassword_HoweverTheUserNameIsTyped(string typed)
    {
        await using var db = await SeedAsync();
        var mail = new FakeMailService(result: true);
        await using var app = Services(mail);
        for (var i = 0; i < LoginLockoutPolicy.MaxFailedAttempts; i++) await LoginAsync(app, Stored, "wrong");
        Assert.True(await db.MemberUsers.Select(u => u.IsWrongAttempt).SingleAsync());

        Assert.IsType<SendOtpResult.Sent>(await ResetAsync(app, s => s.SendOtpAsync(typed)));
        Assert.Equal(Stored, Assert.Single(Assert.Single(mail.Sent).To));
        var code = mail.Code;
        Assert.Equal(0, await db.MemberUsers.Select(u => u.ActivationCode).SingleAsync()); // never saved

        Assert.IsType<VerifyOtpResult.Valid>(await ResetAsync(app, s => s.VerifyOtpAsync(typed, code)));
        Assert.False(await db.MemberUsers.Select(u => u.IsWrongAttempt).SingleAsync());
        Assert.Equal(1, await db.MemberActivityLogs.CountAsync(r => r.Activity == "AccountUnlocked"));
        Assert.IsType<ResetPasswordResult.Success>(
            await ResetAsync(app, s => s.ResetPasswordAsync(typed, code, NewPassword)));
        // verify-otp had already ended the lock, so the reset adds no second row.
        Assert.Equal(1, await db.MemberActivityLogs.CountAsync(r => r.Activity == "AccountUnlocked"));
        Assert.Equal(1, await db.MemberActivityLogs.CountAsync(r => r.Activity == "PasswordReset"));

        Assert.IsType<LoginResult.Success>(await LoginAsync(app, typed, NewPassword));
    }

    [ClaimPostgresTheory]
    [InlineData(0)]
    [InlineData(4)]
    public async Task ResetCode_WithoutALock_RecordsNoAccountUnlocked(int failures)
    {
        await using var db = await SeedAsync();
        var mail = new FakeMailService(result: true);
        await using var app = Services(mail);
        for (var i = 0; i < failures; i++) await LoginAsync(app, Stored, "wrong");
        await ResetAsync(app, s => s.SendOtpAsync(Stored));

        Assert.IsType<VerifyOtpResult.Valid>(await ResetAsync(app, s => s.VerifyOtpAsync(Stored, mail.Code)));

        Assert.Equal(0, await db.MemberUsers.Select(u => u.PasswordAttemptsUsed).SingleAsync());
        Assert.Equal(0, await db.MemberActivityLogs.CountAsync(r => r.Activity == "AccountUnlocked"));
    }

    /// <summary>As the login page does it: straight to reset-password, without verify-otp.</summary>
    [ClaimPostgresTheory]
    [InlineData(0, 0)]
    [InlineData(4, 0)]
    [InlineData(5, 1)]
    public async Task ResetPasswordAlone_RecordsAccountUnlocked_OnlyForALockedAccount(int failures, int rows)
    {
        await using var db = await SeedAsync();
        var mail = new FakeMailService(result: true);
        await using var app = Services(mail);
        for (var i = 0; i < failures; i++) await LoginAsync(app, Stored, "wrong");
        await ResetAsync(app, s => s.SendOtpAsync(Stored));

        Assert.IsType<ResetPasswordResult.Success>(
            await ResetAsync(app, s => s.ResetPasswordAsync(Stored, mail.Code, NewPassword)));

        Assert.False(await db.MemberUsers.Select(u => u.IsWrongAttempt).SingleAsync());
        Assert.Equal(1, await db.MemberActivityLogs.CountAsync(r => r.Activity == "PasswordReset"));
        Assert.Equal(rows, await db.MemberActivityLogs.CountAsync(r => r.Activity == "AccountUnlocked"));
    }

    [ClaimPostgresFact]
    public async Task Signup_ThatCannotBeSaved_LeavesNoMemberAndNoHistory()
    {
        await using var db = await SeedAsync();
        await using var app = Services(new FakeMailService(result: true));
        const string token = "signup-that-fails";
        // The email got an account after this signup was verified, so the insert breaks the unique user name.
        db.TemporaryMembers.Add(new TemporaryMember
        {
            FirstName = "Too", LastName = "Late", Email = Stored, SignupTokenHash = SecretToken.Hash(token), CreatedDateTime = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync();
        app.GetRequiredService<AuthTicketStore>().Grant(
            AuthTicketStore.SignupVerified, SecretToken.Hash(token)!, Stored, SignupService.VerifiedLifetime);

        await using var request = app.CreateAsyncScope();
        await Assert.ThrowsAsync<DbUpdateException>(() => request.ServiceProvider.GetRequiredService<ISignupService>()
            .SetPasswordAsync(new SetPasswordRequest { TempSignupToken = token, Password = NewPassword }));

        Assert.Equal(MemberId, await db.Members.Select(m => m.MemberId).SingleAsync());
        Assert.Empty(await db.MemberActivityLogs.ToListAsync());
    }

    private static async Task<CdnsDbContext> SeedAsync()
    {
        var db = ClaimPgDatabase.OpenFresh(ClaimPgDatabase.ConnectionString());
        var (hash, salt) = new Pbkdf2PasswordHasher().HashNewPassword(Right);
        ClaimSeed.Member(db, MemberId, "Reg", "Istered", Stored, MemberType.Member);
        db.MemberUsers.Add(new MemberUser
        {
            MemberId = MemberId, UserName = Stored, Password = hash, PasswordSalt = salt,
            CreatedDateTime = DateTimeOffset.UtcNow, LastOtpGeneratedDateTime = DateTimeOffset.UtcNow,
            UserStatusType = UserStatusType.Active, MemberType = MemberType.Member,
        });
        await db.SaveChangesAsync();
        return db;
    }

    private static ServiceProvider Services(IMailService mail)
    {
        var environment = new TestEnvironment("Testing");
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Default"] = ClaimPgDatabase.ConnectionString(),
        }).Build();

        return new ServiceCollection()
            .AddLogging()
            .AddHttpContextAccessor()
            .AddSingleton<IConfiguration>(configuration)
            .AddSingleton<IHostEnvironment>(environment)
            .AddInfrastructure(configuration, environment)
            .AddSingleton(mail) // registered last, so it replaces the SMTP one
            .BuildServiceProvider(validateScopes: true);
    }

    private static async Task<LoginResult> LoginAsync(ServiceProvider app, string userName, string password)
    {
        await using var request = app.CreateAsyncScope();
        return await request.ServiceProvider.GetRequiredService<ILoginService>().LoginAsync(userName, password);
    }

    private static async Task<T> ResetAsync<T>(ServiceProvider app, Func<IPasswordResetService, Task<T>> call)
    {
        await using var request = app.CreateAsyncScope();
        return await call(request.ServiceProvider.GetRequiredService<IPasswordResetService>());
    }
}
