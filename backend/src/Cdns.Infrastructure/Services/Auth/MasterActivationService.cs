using Cdns.Application.Auth;
using Cdns.Application.Interfaces;
using Cdns.Application.Security;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Cdns.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System.Globalization;
using Cdns.Domain.Entities.MemberLoginTables;

namespace Cdns.Infrastructure.Services.Auth;

public class MasterActivationService : IMasterActivationService
{
    private readonly CdnsDbContext _db;
    private readonly IPasswordHasher _hasher;
    private readonly IAuthResultIssuer _issuer;
    private readonly AuthTicketStore _tickets;
    private readonly IMemberActivityLogger _activity;
    private readonly ILogger<MasterActivationService> _logger;

    private const string SetPasswordOperation = "MasterActivationService.SetPasswordAsync";

    public MasterActivationService(
        CdnsDbContext db,
        IPasswordHasher hasher,
        IAuthResultIssuer issuer,
        AuthTicketStore tickets,
        IMemberActivityLogger activity,
        ILogger<MasterActivationService> logger)
    {
        _db = db;
        _hasher = hasher;
        _issuer = issuer;
        _tickets = tickets;
        _activity = activity;
        _logger = logger;
    }

    private static bool TryParseMemberId(string subject, out long memberId) =>
        long.TryParse(subject, NumberStyles.None, CultureInfo.InvariantCulture, out memberId);

    private Task<MemberUser?> FindPendingMasterAsync(long memberId, CancellationToken ct) =>
        _db.MemberUsers
            .Include(u => u.Member)
            .Where(PendingMaster.CanActivate)
            .FirstOrDefaultAsync(u => u.MemberId == memberId, ct);

    public async Task<CompleteProfileResult> CompleteProfileAsync(
        string activationToken,
        CompleteProfileRequest request,
        CancellationToken ct = default)
    {
        // Normalize first (null-safe for missing JSON fields), then validate before any DB operation
        var firstName   = (request.FirstName ?? "").Trim();
        var lastName    = (request.LastName ?? "").Trim();
        var mobile      = (request.Mobile ?? "").Replace(" ", "");
        var nic         = (request.Nic ?? "").Trim();
        var designation = (request.Designation ?? "").Trim();

        var fieldErr = ProfileValidator.ValidateProfile(firstName, lastName, mobile, nic, designation);
        if (fieldErr is not null)
            return new CompleteProfileResult.ValidationError(fieldErr.Value.Code, fieldErr.Value.Field);

        // The profile step may repeat; it only reads the ticket.
        if (!_tickets.TryPeek(AuthTicketStore.MasterActivation, activationToken, out var subject)
            || !TryParseMemberId(subject, out var memberId))
            return new CompleteProfileResult.InvalidToken();

        var memberUser = await FindPendingMasterAsync(memberId, ct);
        if (memberUser is null)
            return new CompleteProfileResult.InvalidToken();

        var member = memberUser.Member;
        member.FirstName   = firstName;
        member.LastName    = lastName;
        member.Mobile      = mobile;
        member.Nic         = nic;
        member.Designation = designation;

        await _db.SaveChangesAsync(ct);
        return new CompleteProfileResult.Success();
    }

    public async Task<SetActivationPasswordResult> SetPasswordAsync(
        string activationToken,
        string newPassword,
        CancellationToken ct = default)
    {
        // Checked before claiming so a weak password never holds the ticket.
        if (!PasswordPolicy.IsValid(newPassword))
            return new SetActivationPasswordResult.WeakPassword();

        // Single-use claim: of several parallel calls only one gets past here.
        if (!_tickets.TryClaim(AuthTicketStore.MasterActivation, activationToken, out var subject))
            return new SetActivationPasswordResult.InvalidToken();

        MemberUser? memberUser;
        try
        {
            memberUser = TryParseMemberId(subject, out var memberId)
                ? await FindPendingMasterAsync(memberId, ct)
                : null;

            if (memberUser is null)
            {
                _tickets.Complete(AuthTicketStore.MasterActivation, activationToken);
                return new SetActivationPasswordResult.InvalidToken();
            }

            // All DB mutations run inside a single transaction so that a failure in
            // ClaimCusDecsForMaster (or any later step) rolls back the password change
            // and RequiredEregVerification flip, leaving the master still unactivated
            // and retryable.
            await using var tx = await _db.Database.BeginTransactionAsync(ct);
            try
            {
                var (hash, salt) = _hasher.HashNewPassword(newPassword);

                // Checked again in the UPDATE itself: a master suspended after the lookup above
                // matches no row, so activation can never overwrite the suspension. The filters
                // are ignored because the lookup already applied them.
                var activated = await _db.MemberUsers.IgnoreQueryFilters()
                    .Where(PendingMaster.CanActivate)
                    .Where(u => u.MemberId == memberUser.MemberId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(u => u.Password, hash)
                        .SetProperty(u => u.PasswordSalt, salt)
                        .SetProperty(u => u.RequiredEregVerification, false)
                        .SetProperty(u => u.UserStatusType, UserStatusType.Active), ct);
                if (activated == 0)
                {
                    await tx.RollbackAsync(ct);
                    _tickets.Complete(AuthTicketStore.MasterActivation, activationToken);
                    return new SetActivationPasswordResult.InvalidToken();
                }

                var mapping = await _db.CompanyMemberMappings
                    .FirstOrDefaultAsync(m => m.MemberId == memberUser.MemberId && !m.IsDeleted, ct);

                if (mapping is not null)
                {
                    await SetupDefaultSubscription(memberUser.MemberId, mapping.CompanyId, ct);
                    await ClaimCusDecsForMaster(memberUser.MemberId, mapping.CompanyId, ct);
                }

                await tx.CommitAsync(ct);
            }
            catch
            {
                await tx.RollbackAsync(ct);
                throw;
            }
        }
        catch
        {
            // Rolled back: give the ticket back so the master can retry.
            _tickets.Release(AuthTicketStore.MasterActivation, activationToken);
            throw;
        }

        _tickets.Complete(AuthTicketStore.MasterActivation, activationToken);
        await _activity.LogAsync(memberUser.MemberId, MemberActivityEvent.MasterActivated, SetPasswordOperation);

        // Session issued AFTER commit: cookie writes are not transactional.
        // If IssueAsync fails, the master is fully activated and can log in normally.
        var sessionToken = await _issuer.IssueAsync(memberUser.MemberId, memberUser.UserName, ct);
        return new SetActivationPasswordResult.Success(sessionToken, "Company");
    }

    private async Task SetupDefaultSubscription(long memberId, int companyId, CancellationToken ct)
    {
        // Stub: MemberSubscription requires a SubscriptionId FK to a real Subscriptions row,
        // and no subscription seed data exists yet. Implement once subscription records are seeded:
        //   1. Look up Subscription by SubscriptionTypeEnum matching Member.DefaultSubscriptionType
        //   2. Create SubscriptionRequest (status = Approved) + MemberSubscription (status = Active)
        _logger.LogWarning(
            "SetupDefaultSubscription not yet implemented — member {MemberId} / company {CompanyId} has no subscription",
            memberId, companyId);
        await Task.CompletedTask;
    }

    private async Task ClaimCusDecsForMaster(long memberId, int companyId, CancellationToken ct)
    {
        var now = DateTime.UtcNow;

        var declarantCount = await _db.CusDecs
            .Where(c => c.DeclarantCompanyId == companyId
                     && c.DeclarantClaimedById == null
                     && c.DeclarantDisclaimedById == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.DeclarantClaimedById, memberId)
                .SetProperty(c => c.DeclarantClaimedDateTime, now),
            ct);

        var consigneeCount = await _db.CusDecs
            .Where(c => c.ConsigneeCompanyId == companyId
                     && c.ConsigneeClaimedById == null
                     && c.ConsigneeDisclaimedById == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(c => c.ConsigneeClaimedById, memberId)
                .SetProperty(c => c.ConsigneeClaimedDateTime, now),
            ct);

        _logger.LogInformation(
            "ClaimCusDecsForMaster: member {MemberId} / company {CompanyId} — {D} declarant, {C} consignee CusDecs claimed",
            memberId, companyId, declarantCount, consigneeCount);
    }
}
