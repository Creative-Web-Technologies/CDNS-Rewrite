using System.Net.Mail;
using Cdns.Application.Auth;
using Cdns.Application.Email;
using Cdns.Application.Feature.Profile;
using Cdns.Application.Features.Signup;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Email;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Cdns.Infrastructure.Services;
using Cdns.Infrastructure.Tests.Activity;
using Cdns.Infrastructure.Tests.Email;
using Cdns.Infrastructure.Tests.Ereg;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Cdns.Infrastructure.Tests.Auth;

/// <summary>
/// Signup, password reset, sign-in codes and Master activation through the registered services on PostgreSQL, with
/// every log line of every category captured at the lowest level, the database's own included.
/// Runs under the same conditions as <see cref="LoginLockoutStorePostgresTests"/>.
/// </summary>
[Collection(ClaimPostgresCollection.Name)]
public class AuthLogSecrecyPostgresTests
{
    private const string Tin = "123456789";
    private const string SignupEmail = "new-person@test.lk";
    private const string MasterEmail = "waiting-master@test.lk";
    private const string NewPassword = "NewPass#123";
    private const string EregPassword = "Ereg-Pass#987";
    private const string PasswordTypedAsUserName = "Oops-Wrong-Box#55";

    /// <summary>EnsureCreated does not create the TIN function, so the check is replaced.</summary>
    private sealed class TinOkSignupService(
        CdnsDbContext db, IPasswordHasher hasher, IAuthResultIssuer issuer, IMailService mail, OtpChallengeStore otp,
        SignupPassStore passes, AuthTicketStore tickets, ILogger<SignupService> logger, IMemberActivityLogger activity)
        : SignupService(db, hasher, issuer, mail, otp, passes, tickets, logger, activity)
    {
        protected override Task<int> GetTinStatusAsync(string tin) => Task.FromResult(1);
    }

    /// <summary>Stands in for the mail server and keeps the code its reader would see.</summary>
    private sealed class Mailbox : ISmtpTransport
    {
        public List<string> Codes { get; } = new();

        public async Task SendAsync(SmtpSendSettings settings, MailMessage message, CancellationToken ct)
        {
            using var reader = new StreamReader(message.AlternateViews[0].ContentStream, leaveOpen: true);
            Codes.Add(EmailCode.In(await reader.ReadToEndAsync(ct)));
        }
    }

    [ClaimPostgresTheory]
    [InlineData("Production", false)]
    [InlineData("Staging", false)]
    [InlineData("Development", true)]
    public async Task NoTokenTicketSessionOrPasswordIsEverLogged_AndCodesOnlyInDevelopment(string environment, bool codesShown)
    {
        await using var db = await SeedAsync();
        var mailbox = new Mailbox();
        var logs = new EregServiceTests.CapturingProvider();
        await using var app = Services(environment, mailbox, logs);
        var secrets = new List<string> { NewPassword, EregPassword, PasswordTypedAsUserName };

        // Signup
        var pass = app.GetRequiredService<SignupPassStore>().Issue(Tin);
        var token = (await CallAsync(app, (ISignupService s) => s.RegisterAsync(new RegisterRequest
        {
            Tin = Tin, FirstName = "New", LastName = "Person", Email = SignupEmail, Mobile = "0771234567",
            Nic = "123456789V", Designation = "Clerk", AgreeToTerms = true, SignupPass = pass,
        }))).TempSignupToken;
        Assert.Null(await db.TemporaryMembers.Select(t => t.OneTimePassword).SingleAsync());
        Assert.IsType<SignupVerifyOtpResult.Success>(await CallAsync(app, (ISignupService s) =>
            s.VerifyOtpAsync(new VerifyOtpRequest { TempSignupToken = token, Otp = mailbox.Codes[^1] })));
        var signedUp = Assert.IsType<SignupSetPasswordResult.Success>(await CallAsync(app, (ISignupService s) =>
            s.SetPasswordAsync(new SetPasswordRequest { TempSignupToken = token, Password = NewPassword })));

        // Password reset for the new account
        Assert.IsType<SendOtpResult.Sent>(await CallAsync(app, (IPasswordResetService s) => s.SendOtpAsync(SignupEmail)));
        Assert.All(await db.MemberUsers.Select(u => u.ActivationCode).ToListAsync(), code => Assert.Equal(0, code));
        Assert.IsType<ResetPasswordResult.Success>(await CallAsync(app, (IPasswordResetService s) =>
            s.ResetPasswordAsync(SignupEmail, mailbox.Codes[^1], NewPassword)));

        // Sign-in code: turned on in Settings with a first code, then used to sign in with a second
        _currentMember = await db.MemberUsers.Where(u => u.UserName == SignupEmail).Select(u => u.MemberId).SingleAsync();
        Assert.IsType<SendLoginOtpSetupCodeResult.Sent>(await CallAsync(app,
            (IProfileService s) => s.SendLoginOtpSetupCodeAsync(NewPassword)));
        Assert.IsType<EnableLoginOtpResult.Success>(await CallAsync(app,
            (IProfileService s) => s.EnableLoginOtpAsync(mailbox.Codes[^1])));
        var codeStep = Assert.IsType<LoginResult.OtpRequired>(
            await CallAsync(app, (ILoginService s) => s.LoginAsync(SignupEmail, NewPassword)));
        var signedIn = Assert.IsType<LoginOtpResult.Success>(
            await CallAsync(app, (ILoginOtpService s) => s.VerifyAsync(codeStep.Ticket, mailbox.Codes[^1])));
        Assert.All(await db.MemberUsers.Select(u => u.ActivationCode).ToListAsync(), code => Assert.Equal(0, code));

        // Master activation: a ticket, and no code or email
        var login = Assert.IsType<LoginResult.MasterActivationRequired>(
            await CallAsync(app, (ILoginService s) => s.LoginAsync(MasterEmail, EregPassword)));
        var activated = Assert.IsType<SetActivationPasswordResult.Success>(await CallAsync(app,
            (IMasterActivationService s) => s.SetPasswordAsync(login.ActivationToken, NewPassword)));

        // A password typed in the user name box
        Assert.IsType<LoginResult.InvalidCredentials>(
            await CallAsync(app, (ILoginService s) => s.LoginAsync(PasswordTypedAsUserName, NewPassword)));
        Assert.Contains("Login refused: UnknownUser, member none", logs.All);

        // The history: signup is there (its member was committed first, or the foreign key refuses
        // the row), the refused login is not, and no row names anyone.
        var history = await db.MemberActivityLogs.AsNoTracking().ToListAsync();
        var newMemberId = await db.MemberUsers.Where(u => u.UserName == SignupEmail).Select(u => u.MemberId).SingleAsync();
        Assert.Equal(newMemberId, Assert.Single(history, r => r.Activity == "SignupCompleted").MemberId);
        Assert.DoesNotContain(history, r => r.MemberId is null || r.Activity == "LoginFailed");
        foreach (var hidden in secrets.Append(SignupEmail).Append(Tin).Append(codeStep.Ticket).Concat(mailbox.Codes))
            Assert.All(history, r => Assert.DoesNotContain(hidden, $"{r.Activity} {r.StoredProcedureName} {r.ActivityJson}"));

        secrets.AddRange([pass, token, login.ActivationToken, signedUp.SessionToken, activated.SessionToken,
            codeStep.Ticket, signedIn.SessionToken]);
        Assert.Contains("Microsoft.EntityFrameworkCore", logs.Categories); // the database's own lines are included
        Assert.Contains("INSERT INTO temporary_members", logs.All);
        foreach (var secret in secrets.Append(SignupEmail).Append(MasterEmail))
            Assert.DoesNotContain(secret, logs.All);

        Assert.Equal(4, mailbox.Codes.Count);
        foreach (var code in mailbox.Codes)
            Assert.Equal(codesShown ? 1 : 0, logs.All.Split('\n').Count(line => line.Contains(code)));
    }

    private long _currentMember;

    private static async Task<CdnsDbContext> SeedAsync()
    {
        var db = ClaimPgDatabase.OpenFresh(ClaimPgDatabase.ConnectionString());
        ClaimSeed.Member(db, 900, "Wait", "Ing", MasterEmail, MemberType.CompanyMasterMember);
        db.MemberUsers.Add(new MemberUser
        {
            MemberId = 900, UserName = MasterEmail, Password = "x", PasswordSalt = "x",
            CreatedDateTime = DateTimeOffset.UtcNow, LastOtpGeneratedDateTime = DateTimeOffset.UtcNow,
            UserStatusType = UserStatusType.NotActive, MemberType = MemberType.CompanyMasterMember,
            RequiredEregVerification = true,
        });
        await db.SaveChangesAsync();
        return db;
    }

    private ServiceProvider Services(string environmentName, ISmtpTransport mailServer, ILoggerProvider logs)
    {
        var environment = new TestEnvironment(environmentName);
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Default"] = ClaimPgDatabase.ConnectionString(),
            ["Cdns:Storage:ProfileImagesPath"] = Path.Combine(Path.GetTempPath(), "cdns-tests"),
            ["Smtp:Enabled"] = "true",
            ["Smtp:Host"] = "smtp.example.test",
            ["Smtp:FromAddress"] = "noreply@example.test",
        }).Build();

        return new ServiceCollection()
            .AddLogging(l => l.SetMinimumLevel(LogLevel.Trace).AddProvider(logs))
            .AddHttpContextAccessor()
            .AddSingleton<IConfiguration>(configuration)
            .AddSingleton<IHostEnvironment>(environment)
            .AddInfrastructure(configuration, environment)
            // Registered last, so they replace the ones that would leave the process.
            .AddSingleton(mailServer)
            .AddScoped<IEregService>(_ => new ScriptedEreg(() => true))
            .AddScoped<ISignupService, TinOkSignupService>()
            .AddScoped<ICurrentUser>(_ => new FakeCurrentUser(_currentMember))
            .BuildServiceProvider(validateScopes: true);
    }

    private static async Task<TResult> CallAsync<TService, TResult>(ServiceProvider app, Func<TService, Task<TResult>> call)
        where TService : notnull
    {
        await using var request = app.CreateAsyncScope();
        return await call(request.ServiceProvider.GetRequiredService<TService>());
    }
}
