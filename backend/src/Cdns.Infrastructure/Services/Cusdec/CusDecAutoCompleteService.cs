using System.Text.Json;
using Cdns.Application.Feature.Cusdec;
using Cdns.Application.Feature.Subscriptions;
using Cdns.Application.Interfaces;
using Cdns.Domain.Entities.Company;
using Cdns.Domain.Entities.CompanySubscriptionManagement;
using Cdns.Domain.Entities.MemberLoginTables;
using Cdns.Domain.Entities.MemberSignupTables;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Cdns.Infrastructure.Services.Cusdec;

/// <summary>
/// Automatic CusDec completion. A side is completed for the member who acknowledged it, by the
/// same finished check, subscription check and account check as the Complete button.
/// </summary>
public sealed class CusDecAutoCompleteService(
    CdnsDbContext db,
    IBusinessClock clock,
    ISubscriptionAccessService access,
    IMemberActivityLogger activity,
    ILogger<CusDecAutoCompleteService> logger) : ICusDecAutoCompleteService
{
    private const string SetEnabledOperation = "CusDecAutoCompleteService.SetEnabledAsync";
    private const string RunOperation = "CusDecAutoCompleteService.RunAsync";
    private static readonly CusDecSide[] Sides = [CusDecSide.Declarant, CusDecSide.Consignee];

    /// <summary>How many CusDecs are read at a time. Only tests change it.</summary>
    internal int BatchSize { get; init; } = 200;

    // ── The setting ───────────────────────────────────────────────────────────

    public async Task SetEnabledAsync(long memberId, bool enabled, CancellationToken ct = default)
    {
        if (!(enabled ? await TurnOnAsync(memberId, ct) : await TurnOffAsync(memberId, ct)))
            return; // it already had that value

        await activity.LogAsync(memberId,
            enabled ? MemberActivityEvent.AutoCompleteEnabled : MemberActivityEvent.AutoCompleteDisabled,
            SetEnabledOperation);
    }

    // The setting and the blocks are saved together, so the job never sees one without the other.
    private async Task<bool> TurnOnAsync(long memberId, CancellationToken ct)
    {
        var now = clock.Now();
        var rules = await CusDecFinishingRules.LoadAsync(db, ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var changed = await db.Members
            .Where(m => m.MemberId == memberId && m.AutoCompleteEnabledAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.AutoCompleteEnabledAt, (DateTimeOffset?)now), ct);
        if (changed == 0) return false;

        foreach (var side in Sides)
        {
            var open = CusDecCompletion.OpenFor(db.CusDecs, side, memberId);
            await CusDecCompletion.BlockAsync(CusDecOutcomes.Finished(db, rules, open), side, ct);
        }

        await tx.CommitAsync(ct);
        return true;
    }

    private async Task<bool> TurnOffAsync(long memberId, CancellationToken ct) =>
        await db.Members
            .Where(m => m.MemberId == memberId && m.AutoCompleteEnabledAt != null)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.AutoCompleteEnabledAt, (DateTimeOffset?)null), ct) == 1;

    // ── The run ───────────────────────────────────────────────────────────────

    private sealed record Candidate(long CusDecId, string? Number, long MemberId, int CompanyId);

    public async Task<CusDecAutoCompleteResult> RunAsync(long? onlyMemberId = null, CancellationToken ct = default)
    {
        var rules = await CusDecFinishingRules.LoadAsync(db, ct);
        // Per member: the CusDecs completed by this run, with their numbers.
        var completed = new Dictionary<long, Dictionary<long, string?>>();
        int sides = 0, failed = 0;

        try
        {
            foreach (var side in Sides)
            {
                // Always forward by id: a CusDec that fails or is refused is not read again in this run.
                long lastId = 0;
                while (true)
                {
                    var batch = await ReadBatchAsync(rules, side, onlyMemberId, lastId, ct);
                    foreach (var (item, subscription) in batch.Items)
                    {
                        try
                        {
                            if (!await CompleteOneAsync(rules, side, onlyMemberId, item, subscription, ct)) continue;
                            sides++;
                            if (!completed.TryGetValue(item.MemberId, out var numbers))
                                completed[item.MemberId] = numbers = [];
                            numbers[item.CusDecId] = item.Number;
                        }
                        catch (Exception ex) when (!ct.IsCancellationRequested)
                        {
                            failed++;
                            db.ChangeTracker.Clear();
                            logger.LogError(ex,
                                "Automatic completion failed for CusDec {CusDecId} ({Side} side). It is skipped until the next run.",
                                item.CusDecId, side);
                        }
                    }

                    if (batch.LastId is not { } last) break;
                    lastId = last;
                }
            }
        }
        finally
        {
            // Also when the run stops early: these CusDecs are completed, so their members are told.
            await NotifyAsync(completed);
        }

        return new CusDecAutoCompleteResult(sides, failed);
    }

    /// <summary>
    /// Subscriptions that let their holder complete now: usable, on this side, the setting on and
    /// the account active (the check every signed-in request makes). The key is checked separately.
    /// </summary>
    private IQueryable<MemberSubscription> EligibleSubscriptions(CusDecSide side, long? onlyMemberId)
    {
        var declarant = side == CusDecSide.Declarant;
        return db.MemberSubscriptions
            .Where(SubscriptionUsability.UsableExpression(clock.StartOfToday()))
            .Where(s => (s.SubscriptionTypeEnum == (int)SubscriptionTypeEnum.Declarant) == declarant
                && (onlyMemberId == null || s.MemberId == onlyMemberId)
                && db.Members.Any(m => m.MemberId == s.MemberId && m.AutoCompleteEnabledAt != null)
                && db.MemberUsers.Any(u => u.MemberId == s.MemberId && u.UserStatusType == UserStatusType.Active));
    }

    /// <summary>
    /// The next CusDecs after <paramref name="afterId"/>, each with a subscription whose key is
    /// valid. LastId is where the next batch starts, or null when this was the last one.
    /// </summary>
    private async Task<(List<(Candidate Item, MemberSubscription Subscription)> Items, long? LastId)> ReadBatchAsync(
        CusDecFinishingRules rules, CusDecSide side, long? onlyMemberId, long afterId, CancellationToken ct)
    {
        db.ChangeTracker.Clear(); // subscriptions are read fresh for every batch
        var eligible = EligibleSubscriptions(side, onlyMemberId);
        var ready = CusDecCompletion.ReadyForAutomatic(
            db, rules, db.CusDecs.Where(c => c.CusDecId > afterId), side, eligible);

        var candidates = await (side == CusDecSide.Declarant
                ? ready.OrderBy(c => c.CusDecId).Take(BatchSize).Select(c => new Candidate(
                    c.CusDecId, c.CusDecNumber, c.DeclarantClaimedById!.Value, c.DeclarantCompanyId!.Value))
                : ready.OrderBy(c => c.CusDecId).Take(BatchSize).Select(c => new Candidate(
                    c.CusDecId, c.CusDecNumber, c.ConsigneeClaimedById!.Value, c.ConsigneeCompanyId!.Value)))
            .ToListAsync(ct);
        if (candidates.Count == 0) return ([], null);

        var memberIds = candidates.Select(c => c.MemberId).Distinct().ToList();
        var verified = (await access.GetUsableAsync(
                eligible.Where(s => memberIds.Contains(s.MemberId)), clock.StartOfToday(), ct))
            .ToLookup(s => (s.MemberId, s.CompanyId));

        var items = candidates
            .Where(c => verified.Contains((c.MemberId, c.CompanyId)))
            .Select(c => (c, verified[(c.MemberId, c.CompanyId)].First()))
            .ToList();
        return (items, candidates.Count < BatchSize ? null : candidates[^1].CusDecId);
    }

    /// <summary>
    /// One conditional UPDATE that repeats every condition of the batch query, and the history row,
    /// in one transaction. False when something changed since the batch was read.
    /// </summary>
    private async Task<bool> CompleteOneAsync(
        CusDecFinishingRules rules, CusDecSide side, long? onlyMemberId, Candidate item,
        MemberSubscription subscription, CancellationToken ct)
    {
        var now = clock.Now();
        var verified = EligibleSubscriptions(side, onlyMemberId).Where(s =>
            s.MemberSubscriptionId == subscription.MemberSubscriptionId && s.Key == subscription.Key);
        var ready = CusDecCompletion.ReadyForAutomatic(
            db, rules, db.CusDecs.Where(c => c.CusDecId == item.CusDecId), side, verified);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await CusDecCompletion.CompleteAsync(ready, side, item.MemberId, now.UtcDateTime, ct) == 0)
            return false;

        db.MemberActivityLogs.Add(new MemberActivityLog
        {
            MemberId = item.MemberId,
            Activity = nameof(MemberActivityEvent.CusDecAutoCompleted),
            ActivityJson = HistoryDetails(item.CusDecId, side),
            StoredProcedureName = RunOperation,
            LogDateTime = now, // the completion time too: see MasterMemberService
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    /// <summary>The CusDec id and side, as stored in ActivityJson of a CusDecAutoCompleted row.</summary>
    internal static string HistoryDetails(long cusDecId, CusDecSide side) =>
        JsonSerializer.Serialize(new { cusDecId, side = side.ToString() });

    // ── Notifications ─────────────────────────────────────────────────────────

    /// <summary>One in-app notification per member. No email.</summary>
    private async Task NotifyAsync(Dictionary<long, Dictionary<long, string?>> completed)
    {
        foreach (var (memberId, cusDecs) in completed)
        {
            try
            {
                var one = cusDecs.Count == 1;
                var (id, number) = cusDecs.First();
                db.MemberNotifications.Add(new MemberNotification
                {
                    MemberId = memberId,
                    Title = one ? "CusDec completed automatically" : "CusDecs completed automatically",
                    Message = one
                        ? $"CusDec {(string.IsNullOrWhiteSpace(number) ? $"#{id}" : number)} reached a final status, so CDNS completed it for you."
                        : $"{cusDecs.Count} CusDecs reached a final status, so CDNS completed them for you.",
                    NotificationDateTime = clock.Now(),
                    CusDecId = one ? id : null,
                    IsSeen = false,
                    ShowOnHome = true,
                    IsDeleted = false,
                    NotificationType = NotificationType.Success,
                });
                await db.SaveChangesAsync(CancellationToken.None);
            }
            catch (Exception ex)
            {
                db.ChangeTracker.Clear();
                logger.LogError(ex, "Automatic completion could not notify member {MemberId}.", memberId);
            }
        }
    }
}
