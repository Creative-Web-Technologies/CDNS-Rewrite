using System.Text;
using Cdns.Api.Endpoints.Auth;
using Cdns.Application.Auth;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.CompanySubscriptionManagement;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Entities.MemberSignupTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.ExternalServices;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Cdns.Infrastructure.Services.Auth;
using Cdns.Infrastructure.Tests.Activity;
using Cdns.Infrastructure.Tests.AuthLimits;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cdns.Infrastructure.Tests.Auth;

/// <summary>A Master's first login: who may activate, and what happens when eReg gives no answer.</summary>
public class MasterActivationTests
{
    private const long MasterId = 1;
    private const string Email = "master@test";
    private const string NewPassword = "NewPass#123";
    private static readonly CompleteProfileRequest Profile = new("New", "Name", "0771234567", "200012345678", "Director");

    private static CdnsDbContext SeedMaster(UserStatusType status)
    {
        var db = TestHelpers.CreateDb(ActivityTestDoubles.NewDbName());
        db.MemberUsers.Add(new MemberUser
        {
            MemberId = MasterId, UserName = Email, Password = "old-hash", PasswordSalt = "old-salt",
            MemberType = MemberType.CompanyMasterMember, UserStatusType = status, RequiredEregVerification = true,
            Member = new Member { MemberId = MasterId, Email = Email, FirstName = "Old", LastName = "Name" },
        });
        db.SaveChanges();
        return db;
    }

    internal static MasterActivationService Activation(
        CdnsDbContext db, AuthTicketStore tickets, IMemberActivityLogger activity, IPasswordHasher? hasher = null) =>
        new(db, hasher ?? new Pbkdf2PasswordHasher(), new LockoutTestKit.StubIssuer(), tickets, activity,
            NullLogger<MasterActivationService>.Instance);

    internal static AuthTicketStore Tickets() => new(TestCache.Create(), TimeProvider.System);

    internal static string Issue(AuthTicketStore tickets) =>
        tickets.Issue(AuthTicketStore.MasterActivation, MasterId.ToString(), TimeSpan.FromMinutes(15));

    // ── Before eReg is called ─────────────────────────────────────────────────

    [Theory]
    [InlineData(UserStatusType.Suspended)]
    [InlineData(UserStatusType.Deactivated)]
    [InlineData((UserStatusType)99)] // a status added later is refused until someone allows it
    public async Task Login_BlockedMaster_NeverReachesEreg_AndGetsTheGenericAnswer(UserStatusType status)
    {
        await using var db = SeedMaster(status);
        var ereg = new ScriptedEreg(() => true);
        var hasher = new RecordingHasher();

        var result = await LockoutTestKit.Login(db, ActivityTestDoubles.RealLogger(db), LockoutTestKit.Store(db),
            hasher: hasher, ereg: ereg).LoginAsync(Email, "right-ereg-password");

        Assert.IsType<LoginResult.InvalidCredentials>(result);
        Assert.Equal(0, ereg.Calls);
        Assert.Single(hasher.Checked); // the dummy check: same cost as an unknown user
        Assert.Equal(0, db.MemberUsers.Single().PasswordAttemptsUsed);
        Assert.Empty(db.MemberActivityLogs);
    }

    [Theory]
    [InlineData(UserStatusType.NotActive)]
    [InlineData(UserStatusType.Active)] // set when an administrator unblocks a waiting Master
    public async Task Login_WaitingMaster_IsCheckedByEreg_AndStartsActivation(UserStatusType status)
    {
        await using var db = SeedMaster(status);
        var ereg = new ScriptedEreg(() => true);

        var result = await LockoutTestKit.Login(db, ActivityTestDoubles.RealLogger(db), LockoutTestKit.Store(db),
            ereg: ereg).LoginAsync(Email, "right-ereg-password");

        Assert.IsType<LoginResult.MasterActivationRequired>(result);
        Assert.Equal(1, ereg.Calls);
    }

    // ── Before activation completes ───────────────────────────────────────────

    [Theory]
    [InlineData(UserStatusType.Suspended)]
    [InlineData(UserStatusType.Deactivated)]
    public async Task Activation_MasterBlockedAfterLogin_IsRefused_AndNothingChanges(UserStatusType status)
    {
        await using var db = SeedMaster(status);
        var tickets = Tickets();
        var ticket = Issue(tickets);
        var activity = new RecordingActivityLogger();
        var service = Activation(db, tickets, activity);

        Assert.IsType<CompleteProfileResult.InvalidToken>(await service.CompleteProfileAsync(ticket, Profile));
        Assert.IsType<SetActivationPasswordResult.InvalidToken>(await service.SetPasswordAsync(ticket, NewPassword));

        var user = db.MemberUsers.AsNoTracking().Include(u => u.Member).Single();
        Assert.Equal(status, user.UserStatusType);
        Assert.True(user.RequiredEregVerification);
        Assert.Equal("old-hash", user.Password);
        Assert.Equal("Old", user.Member.FirstName);
        Assert.Empty(activity.Calls);
        Assert.False(tickets.TryPeek(AuthTicketStore.MasterActivation, ticket, out _)); // must sign in again
    }

    [Theory]
    [InlineData("Dir\0ector")]
    [InlineData("Managing\tDirector")]
    public async Task Profile_DesignationWithAControlCharacter_IsRefused_AndNothingIsSaved(string designation)
    {
        await using var db = SeedMaster(UserStatusType.NotActive);
        var tickets = Tickets();

        var result = await Activation(db, tickets, new RecordingActivityLogger())
            .CompleteProfileAsync(Issue(tickets), Profile with { Designation = designation });

        Assert.Equal(new CompleteProfileResult.ValidationError("InvalidDesignation", "designation"), result);
        Assert.Equal("Old", db.Members.AsNoTracking().Single().FirstName);
    }

    // ── eReg unavailable ──────────────────────────────────────────────────────

    [Fact]
    public async Task ClosedEreg_NeverUsesAnAttemptOrLocksTheMaster()
    {
        await using var db = SeedMaster(UserStatusType.NotActive);
        var login = LockoutTestKit.Login(db, ActivityTestDoubles.RealLogger(db), LockoutTestKit.Store(db),
            ereg: new ClosedEregService(NullLogger<ClosedEregService>.Instance));

        for (var i = 0; i < 6; i++)
            await Assert.ThrowsAsync<EregUnavailableException>(() => login.LoginAsync(Email, "right-ereg-password"));

        var user = db.MemberUsers.AsNoTracking().Single();
        Assert.Equal(0, user.PasswordAttemptsUsed);
        Assert.False(user.IsWrongAttempt);
        Assert.Empty(db.MemberActivityLogs);
    }

    private sealed class StubLogin(Func<LoginResult> answer) : ILoginService
    {
        public Task<LoginResult> LoginAsync(string userName, string password, CancellationToken ct = default) =>
            Task.FromResult(answer());
    }

    private static async Task<(int Status, string Body)> PostLoginAsync(Func<LoginResult> answer)
    {
        var result = await AuthEndpoints.LoginAsync(new LoginRequest("u", "p"), new StubLogin(answer), CancellationToken.None);
        var body = new MemoryStream();
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider(),
            Response = { Body = body },
        };
        await result.ExecuteAsync(context);
        return (context.Response.StatusCode, Encoding.UTF8.GetString(body.ToArray()));
    }

    [Fact]
    public async Task LoginEndpoint_TellsUnavailableApartFromAWrongPassword()
    {
        // The code is what the login page uses to show "try again later".
        Assert.Equal((503, """{"code":"EregUnavailable"}"""),
            await PostLoginAsync(() => throw new EregUnavailableException("down")));
        Assert.Equal((401, """{"code":"InvalidCredentials"}"""),
            await PostLoginAsync(() => new LoginResult.InvalidCredentials()));
    }
}

/// <summary>
/// Completing an activation, on PostgreSQL: it needs a transaction and conditional UPDATEs, which the
/// InMemory provider does not have. Runs under the same conditions as <see cref="LoginLockoutStorePostgresTests"/>.
/// </summary>
[Collection(ClaimPostgresCollection.Name)]
public class MasterActivationPostgresTests
{
    private const long MasterId = 1;
    private const int CompanyId = 1;
    private const string NewPassword = "NewPass#123";

    private static CdnsDbContext Seed(UserStatusType status)
    {
        var db = ClaimPgDatabase.OpenFresh(ClaimPgDatabase.ConnectionString());
        ClaimSeed.Company(db, CompanyId, "Test Co", "100000009");
        ClaimSeed.Member(db, MasterId, "Mas", "Ter", "master@test", MemberType.CompanyMasterMember);
        db.CompanyMemberMappings.Add(new CompanyMemberMapping { CompanyId = CompanyId, MemberId = MasterId });
        db.MemberUsers.Add(new MemberUser
        {
            MemberId = MasterId, UserName = "master@test", Password = "old-hash", PasswordSalt = "old-salt",
            CreatedDateTime = DateTimeOffset.UtcNow, LastOtpGeneratedDateTime = DateTimeOffset.UtcNow,
            MemberType = MemberType.CompanyMasterMember, UserStatusType = status, RequiredEregVerification = true,
        });
        ClaimSeed.AddCusDec(db, 1, declarantCompanyId: CompanyId);
        db.SaveChanges();
        return db;
    }

    private static Task<MemberUser> UserAsync(CdnsDbContext db) => db.MemberUsers.AsNoTracking().SingleAsync();

    [ClaimPostgresTheory]
    [InlineData(UserStatusType.NotActive)]
    [InlineData(UserStatusType.Active)]
    public async Task WaitingMaster_IsActivated_AndRecordedOnce(UserStatusType status)
    {
        await using var db = Seed(status);
        var tickets = MasterActivationTests.Tickets();
        var ticket = MasterActivationTests.Issue(tickets);
        var service = MasterActivationTests.Activation(db, tickets, ActivityTestDoubles.RealLogger(db));

        Assert.IsType<SetActivationPasswordResult.Success>(await service.SetPasswordAsync(ticket, NewPassword));
        Assert.IsType<SetActivationPasswordResult.InvalidToken>(await service.SetPasswordAsync(ticket, NewPassword));

        var user = await UserAsync(db);
        Assert.Equal(UserStatusType.Active, user.UserStatusType);
        Assert.False(user.RequiredEregVerification);
        Assert.True(new Pbkdf2PasswordHasher().Verify(NewPassword, user.Password, user.PasswordSalt));
        Assert.Equal(MasterId, (await db.CusDecs.AsNoTracking().SingleAsync()).DeclarantClaimedById);

        var row = Assert.Single(await db.MemberActivityLogs.AsNoTracking().ToListAsync());
        Assert.Equal("MasterActivated", row.Activity);
        Assert.Equal(MasterId, row.MemberId);
        Assert.DoesNotContain(NewPassword, row.ActivityJson);
    }

    /// <summary>Blocks the Master from another connection after activation has looked them up.</summary>
    private sealed class BlockingHasher(UserStatusType status) : IPasswordHasher
    {
        public (string Hash, string Salt) HashNewPassword(string plainPassword)
        {
            using var admin = ClaimPgDatabase.OpenAdditional(ClaimPgDatabase.ConnectionString());
            admin.MemberUsers.Single(u => u.MemberId == MasterId).UserStatusType = status;
            admin.SaveChanges();
            return new Pbkdf2PasswordHasher().HashNewPassword(plainPassword);
        }

        public bool Verify(string plainPassword, string storedHash, string storedSalt) => throw new NotSupportedException();
    }

    [ClaimPostgresTheory]
    [InlineData(UserStatusType.Suspended)]
    [InlineData(UserStatusType.Deactivated)]
    public async Task MasterBlockedWhileActivationRuns_StaysBlocked_AndNothingIsRecorded(UserStatusType status)
    {
        await using var db = Seed(UserStatusType.NotActive);
        var tickets = MasterActivationTests.Tickets();
        var service = MasterActivationTests.Activation(
            db, tickets, ActivityTestDoubles.RealLogger(db), new BlockingHasher(status));

        Assert.IsType<SetActivationPasswordResult.InvalidToken>(
            await service.SetPasswordAsync(MasterActivationTests.Issue(tickets), NewPassword));

        var user = await UserAsync(db);
        Assert.Equal(status, user.UserStatusType);
        Assert.True(user.RequiredEregVerification);
        Assert.Equal("old-hash", user.Password);
        Assert.Null((await db.CusDecs.AsNoTracking().SingleAsync()).DeclarantClaimedById);
        Assert.Empty(await db.MemberActivityLogs.ToListAsync());
    }
}
