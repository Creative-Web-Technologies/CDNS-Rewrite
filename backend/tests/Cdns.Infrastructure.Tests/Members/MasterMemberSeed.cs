using Cdns.Domain.Entities.CompanySubscriptionManagement;
using Cdns.Domain.Entities.CusdecTables;
using Cdns.Domain.Entities.Company;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Entities.MemberSignupTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;

namespace Cdns.Infrastructure.Tests.Members;

/// <summary>
/// One shared fixture for the Master members tests. Master A (10) manages company A (5);
/// Master B (20) manages company B (6). Each test gets its own in-memory database.
/// </summary>
internal static class MasterMemberSeed
{
    public static readonly DateTimeOffset Now = new(2026, 12, 16, 4, 30, 0, TimeSpan.Zero);

    public const long MasterA = 10, MasterB = 20, MasterC = 30;
    public const int CompanyA = 5, CompanyB = 6;

    /// <summary>Connected to company A, with an active subscription and a subscription under company B.</summary>
    public const long Alice = 1;
    /// <summary>Only company B: must be invisible to Master A.</summary>
    public const long Bob = 2;
    /// <summary>Pending request only.</summary>
    public const long Carol = 3;
    /// <summary>Rejected request only.</summary>
    public const long Dan = 4;
    /// <summary>Soft-deleted, with an active subscription under company A.</summary>
    public const long Eve = 5;
    /// <summary>Approved subscription that has expired.</summary>
    public const long Frank = 6;

    private const string ChromeWindows =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36";

    public static CdnsDbContext Create() => TestHelpers.CreateDb(Guid.NewGuid().ToString());

    public static async Task<CdnsDbContext> SeedAsync()
    {
        var db = Create();

        db.Companies.AddRange(
            new Company { CompanyId = CompanyA, CompanyName = "Corp A", TinNumber = "111111111", IsDeleted = false },
            new Company { CompanyId = CompanyB, CompanyName = "Corp B", TinNumber = "222222222", IsDeleted = false });

        db.Members.AddRange(
            Person(MasterA, "Master", "Alpha", MemberType.CompanyMasterMember),
            Person(MasterB, "Master", "Beta", MemberType.CompanyMasterMember),
            Person(MasterC, "Master", "Gamma", MemberType.CompanyMasterMember),
            Person(Alice, "Alice", "Perera"),
            Person(Bob, "Bob", "Fernando"),
            Person(Carol, "Carol", "Silva"),
            Person(Dan, "Dan", "Jayasuriya"),
            Person(Eve, "Eve", "Deleted", isDeleted: true),
            Person(Frank, "Frank", "Expired"));

        db.CompanyMemberMappings.AddRange(
            new CompanyMemberMapping { CompanyMemberMappingId = 1, CompanyId = CompanyA, MemberId = MasterA },
            new CompanyMemberMapping { CompanyMemberMappingId = 2, CompanyId = CompanyB, MemberId = MasterB },
            new CompanyMemberMapping { CompanyMemberMappingId = 3, CompanyId = CompanyA, MemberId = MasterC });

        // Requests. Master C also has a pending request under company A: must be excluded as a Master.
        db.SubscriptionRequests.AddRange(
            Request(1, Alice, CompanyA, 1, requested: Now.AddDays(-30), respond: Now.AddDays(-29), responder: MasterA),
            Request(2, Alice, CompanyB, 1, requested: Now.AddDays(-40), respond: Now.AddDays(-39), responder: MasterB),
            Request(3, Bob, CompanyB, 1, requested: Now.AddDays(-20), respond: Now.AddDays(-19), responder: MasterB),
            Request(4, Carol, CompanyA, 0, requested: Now.AddDays(-2)),
            Request(5, Dan, CompanyA, 2, requested: Now.AddDays(-5), respond: Now.AddDays(-4), responder: MasterA),
            Request(6, Eve, CompanyA, 1, requested: Now.AddDays(-50), respond: Now.AddDays(-49), responder: MasterA),
            Request(7, Frank, CompanyA, 1, requested: Now.AddDays(-200), respond: Now.AddDays(-199), responder: MasterA),
            Request(8, MasterC, CompanyA, 0, requested: Now.AddDays(-1)));

        db.MemberSubscriptions.AddRange(
            Subscription(100, Alice, CompanyA, MasterA, 1, start: Now.AddDays(-30), expiry: Now.AddDays(180)),
            Subscription(101, Alice, CompanyB, MasterB, 2, start: Now.AddDays(-40), expiry: Now.AddDays(150)),
            Subscription(102, Bob, CompanyB, MasterB, 3, start: Now.AddDays(-20), expiry: Now.AddDays(340)),
            Subscription(103, Eve, CompanyA, MasterA, 6, start: Now.AddDays(-50), expiry: Now.AddDays(300)),
            Subscription(104, Frank, CompanyA, MasterA, 7, start: Now.AddDays(-200), expiry: Now.AddDays(-10)));

        // Logins. Eve is deleted, so her row must not appear. Carol has one, but is not visible.
        db.MemberUserLoginDetails.AddRange(
            Login(1, Alice, Now.AddDays(-2)),
            Login(2, Alice, Now.AddDays(-1)),
            Login(3, Carol, Now.AddHours(-3)),
            Login(4, Eve, Now.AddHours(-1)));

        // Account events. Alice: 3 failures in 15 minutes, a lockout, a logout. Carol and Dan: failures
        // that must stay hidden because they have no subscription under company A.
        db.MemberActivityLogs.AddRange(
            Activity(1, Alice, "LoginFailed", Now.AddMinutes(-60)),
            Activity(2, Alice, "LoginFailed", Now.AddMinutes(-55)),
            Activity(3, Alice, "LoginFailed", Now.AddMinutes(-50)),
            Activity(4, Alice, "AccountLocked", Now.AddHours(-2)),
            Activity(5, Alice, "Logout", Now.AddMinutes(-30)),
            Activity(6, Carol, "LoginFailed", Now.AddMinutes(-10)),
            Activity(7, Carol, "LoginFailed", Now.AddMinutes(-9)),
            Activity(8, Carol, "LoginFailed", Now.AddMinutes(-8)),
            Activity(9, Dan, "AccountLocked", Now.AddMinutes(-7)));

        // CusDecs. Company A disclaims by Alice: five within 40 minutes (R5 at threshold).
        db.CusDecs.AddRange(
            CusDec(201, declarantCompany: CompanyA, declarantDisclaimedBy: Alice, declarantDisclaimedAt: Now.AddMinutes(-5)),
            CusDec(202, declarantCompany: CompanyA, declarantDisclaimedBy: Alice, declarantDisclaimedAt: Now.AddMinutes(-15)),
            CusDec(203, declarantCompany: CompanyA, declarantDisclaimedBy: Alice, declarantDisclaimedAt: Now.AddMinutes(-25)),
            CusDec(204, declarantCompany: CompanyA, declarantDisclaimedBy: Alice, declarantDisclaimedAt: Now.AddMinutes(-35)),
            CusDec(205, declarantCompany: CompanyA, declarantDisclaimedBy: Alice, declarantDisclaimedAt: Now.AddMinutes(-45)),

            // Company B disclaims by Alice: must not count toward Master A's R5.
            CusDec(206, declarantCompany: CompanyB, declarantDisclaimedBy: Alice, declarantDisclaimedAt: Now.AddMinutes(-3)),
            CusDec(207, declarantCompany: CompanyB, declarantDisclaimedBy: Alice, declarantDisclaimedAt: Now.AddMinutes(-6)),
            CusDec(208, declarantCompany: CompanyB, declarantDisclaimedBy: Alice, declarantDisclaimedAt: Now.AddMinutes(-9)),

            // Acknowledged by Alice on company B only: must never appear under Master A.
            new CusDec
            {
                CusDecId = 300, CusDecNumber = "CD-OTHER-COMPANY", DeclarantCompanyId = CompanyB,
                DeclarantClaimedById = Alice, DeclarantClaimedDateTime = Now.AddMinutes(-10).UtcDateTime,
                GlobalIdentity = Guid.NewGuid(), CusDecExternalSystemNumber = 300,
            },

            // Declarant completed by Alice on company A.
            new CusDec
            {
                CusDecId = 301, CusDecNumber = "CD-301", DeclarantCompanyId = CompanyA,
                DeclarantCompletedById = Alice, DeclarantCompletedDateTime = Now.AddHours(-2).UtcDateTime,
                GlobalIdentity = Guid.NewGuid(), CusDecExternalSystemNumber = 301,
            },

            // Consignee acknowledged by Alice on company A.
            new CusDec
            {
                CusDecId = 302, CusDecNumber = "CD-302", ConsigneeCompanyId = CompanyA,
                ConsigneeClaimedById = Alice, ConsigneeClaimedDateTime = Now.AddHours(-3).UtcDateTime,
                GlobalIdentity = Guid.NewGuid(), CusDecExternalSystemNumber = 302,
            });

        // Deactivation of Alice's company A subscription by Master A, and one by Master B on company B.
        db.MemberSubscriptionStatusHistories.AddRange(
            new MemberSubscriptionStatusHistory
            {
                MemberSubscriptionStatusHistoryId = 1, MemberSubscriptionId = 100,
                MemberSubscriptionStatusEnum = (int)MemberSubscriptionStatusEnum.Deactivate,
                MasterMemberId = MasterA, Comment = "Reported", CreatedDateTime = Now.AddDays(-1),
            },
            new MemberSubscriptionStatusHistory
            {
                MemberSubscriptionStatusHistoryId = 2, MemberSubscriptionId = 101,
                MemberSubscriptionStatusEnum = (int)MemberSubscriptionStatusEnum.Deactivate,
                MasterMemberId = MasterB, Comment = "Other company", CreatedDateTime = Now.AddDays(-1),
            });

        await db.SaveChangesAsync();
        return db;
    }

    public static Member Person(long id, string first, string last, MemberType type = MemberType.Member, bool isDeleted = false) => new()
    {
        MemberId = id, FirstName = first, LastName = last,
        Email = $"{first.ToLowerInvariant()}@test.cdns", MemberType = type, IsDeleted = isDeleted,
    };

    /// <param name="status">0 pending, 1 approved, 2 rejected, 3 cancelled.</param>
    public static SubscriptionRequest Request(
        long id, long memberId, int companyId, int status,
        DateTimeOffset requested, DateTimeOffset? respond = null, long? responder = null) => new()
    {
        SubscriptionRequestId = id, MemberId = memberId, CompanyId = companyId,
        SubscriptionRequestStatusEnum = status, RequestedDateTime = requested,
        RespondDateTime = respond, ResponderId = responder,
        SubscriptionRequestNumber = $"SR-{id:D6}", GlobalIdentity = Guid.NewGuid(), IsDeleted = false,
    };

    public static MemberSubscription Subscription(
        long id, long memberId, int companyId, long masterId, long requestId,
        DateTimeOffset start, DateTimeOffset expiry, int status = (int)MemberSubscriptionStatusEnum.Activate) => new()
    {
        MemberSubscriptionId = id, MemberId = memberId, CompanyId = companyId,
        CompanyMasterMemberId = masterId, SubscriptionRequestId = requestId, SubscriptionId = 1,
        StartDate = start, ExpiryDate = expiry, MemberSubscriptionStatusEnum = status,
        SubscriptionName = "Declarant Plan", SubscriptionTypeEnum = 1,
        MemberSubscriptionNumber = $"MS-{id}", GlobalIdentity = Guid.NewGuid(),
    };

    public static MemberUserLoginDetail Login(long id, long memberId, DateTimeOffset at) => new()
    {
        MemberUserLoginDetailId = id, MemberId = memberId, LoginDateTime = at,
        IpAddress = "10.0.0.1", UserAgent = ChromeWindows,
    };

    public static MemberActivityLog Activity(long id, long memberId, string activity, DateTimeOffset at) => new()
    {
        MemberActivityLogId = id, MemberId = memberId, Activity = activity,
        LogDateTime = at, ActivityJson = "{}", StoredProcedureName = "Test",
    };

    public static CusDec CusDec(
        long id, int? declarantCompany = null, int? consigneeCompany = null,
        long? declarantDisclaimedBy = null, DateTimeOffset? declarantDisclaimedAt = null) => new()
    {
        CusDecId = id, CusDecNumber = $"CD-{id}",
        DeclarantCompanyId = declarantCompany, ConsigneeCompanyId = consigneeCompany,
        DeclarantDisclaimedById = declarantDisclaimedBy,
        DeclarantDisclaimedDateTime = declarantDisclaimedAt?.UtcDateTime,
        GlobalIdentity = Guid.NewGuid(), CusDecExternalSystemNumber = id,
    };
}
