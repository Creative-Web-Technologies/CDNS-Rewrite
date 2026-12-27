# 02 — Services, Data and Sync

**Audit part 3 of 6 — read only. No fixes.**

Branch: `feature/QA-Testing` · Commit: `4792955f96869d055a762e0fca204c08071e4d40`

---

## Section A — Service and Helper Inventory

### A1. Auth — LoginService (`Services/Auth/LoginService.cs`, 126 lines)

**Responsibility:** Authenticates a username+password, issues a session cookie.

**Callers:** `AuthEndpoints.cs:16` → `POST /api/auth/login`

**Business rules:**
- Attempt lockout: at most 5 password checks per 20-minute window, measured from the window's first attempt. The fifth failure sets `IsWrongAttempt = true` on `MemberUser`; requests return `AccountLocked` until more than 20 minutes have passed since `LastLoginAttemptDateTime`, when the next attempt clears the lock and opens a new window.
- The counter is on `member_users` (`PasswordAttemptsUsed`, `PasswordAttemptWindowStart`; `ILoginLockoutStore` / `LoginLockoutStore`, limits in `LoginLockoutPolicy`). An attempt is reserved by one conditional UPDATE before the password check or eReg call; if that write fails, nothing is checked. Locking, giving an attempt back and completing a login are also single conditional UPDATEs, tied to the window the attempt was reserved in. The counter survives restarts and is shared by every instance. `member_activity_logs` rows are written afterwards, best effort, as history only.
- Master activation path: if `MemberType == CompanyMasterMember && RequiredEregVerification`, credentials are validated against `IEregService.ValidateMasterActivation` (`FakeEregService` in Development, otherwise the real `EregService`, or `ClosedEregService` when eReg is not configured). No answer from eReg is `EregUnavailableException`: the attempt is given back and login returns 503 `EregUnavailable`. On success returns `MasterActivationRequired(GlobalIdentity)`. The failed-attempt lockout applies here too.
- Status check: a Master waiting for activation may be `NotActive` or `Active` (`PendingMaster.cs`); `Suspended` and `Deactivated` ones are refused before eReg is called, and again when activation completes. Every other account must be `Active`.
- Sign-in code: when `IsActiveOtp` is on, a correct password gives back its own attempt only (earlier failures still count) and `LoginOtpService` emails a code to the account email. Its `VerifyAsync` reserves an attempt per code, and on the right one does the success step below. Signing in again while the send limit applies reuses the live code. Added 27 Dec 2026.
- On success: writes `LastLoginAttemptDateTime`, calls `IAuthResultIssuer.IssueAsync`, and logs `LoginSucceeded`, which restarts the failure count.

**Queries:** `MemberUsers.Include(Member).FirstOrDefaultAsync` with `AsNoTracking`. One UPDATE to reserve the attempt and one to settle it (lock on the fifth failure, clear on success), each in its own scope, so no connection is held while the password is checked.

**Cancellation:** `CancellationToken` passed through all async calls.

**Problems:** None open. SVC-6 (ClosedEregService always fails production master login) was resolved on 24 Dec 2026.

---

### A2. Auth — MasterActivationService (`Services/Auth/MasterActivationService.cs`, 161 lines)

**Responsibility:** Two-step master activation: profile completion + password set.

**Callers:** `AuthEndpoints.cs:84` and `:102`

**Business rules:**
- Token = `MemberUser.GlobalIdentity` (Guid). Valid only for `CompanyMasterMember` with `RequiredEregVerification = true`.
- Profile step: validates fields via `ProfileValidator.ValidateProfile`; updates `Member` fields.
- Password step: validates password policy, runs in a DB transaction, hashes password, sets `RequiredEregVerification = false` and `UserStatusType = Active`, then calls `SetupDefaultSubscription` (stub — logs a warning, does nothing) and `ClaimCusDecsForMaster`.
- `ClaimCusDecsForMaster`: bulk-claims all unclaimed, undisclaimed CusDecs for the master's company on both Declarant and Consignee sides using `ExecuteUpdateAsync`. Uses `DateTime.UtcNow` directly (not `IBusinessClock`). Session issued after commit so a failed `IssueAsync` leaves the master activated and able to log in normally.

**Problems:** See SVC-3 (SetupDefaultSubscription is stub), SVC-9 (DateTime.UtcNow bypass).

---

### A3. Auth — PasswordResetService (`Services/Auth/PasswordResetService.cs`, 102 lines)

**Responsibility:** OTP-based password reset.

**Callers:** `AuthEndpoints.cs:124` (send), `:132` (verify — dead from frontend), `:146` (reset)

**Business rules:**
- OTP: 6 digits, held only in memory: valid for 10 minutes, 5 wrong tries, single use (`OtpChallengeStore`). `ActivationCode` is set to 0 (empty). `IsActiveOtp` is not touched.
- `VerifyOtpAsync`: validates format, clears `IsWrongAttempt` (unlocks account) and the attempt counter in one save, then logs `AccountUnlocked`.
- `ResetPasswordAsync`: validates OTP inline (no separate verify call needed); if valid, loads and deletes ALL existing sessions, hashes new password, clears `IsWrongAttempt` and the attempt counter, all in one save, then logs `PasswordReset`.
- The code is emailed by `MailService`. In Development it is also printed to the terminal. See SVC-4 (resolved).

---

### A4. Auth — MemberLoginSessionIssuer (`Services/Auth/MemberLoginSessionIssuer.cs`, 81 lines)

**Responsibility:** Issues `session_id` cookie, records login audit row.

**Callers:** `LoginService`, `MasterActivationService.SetPasswordAsync`, `SignupService.SetPasswordAsync`

**Business rules:**
- Session cookie: `HttpOnly = true`; `Secure = !IsDevelopment()`; `SameSite = Lax`; expires in 8 hours (hardcoded; no DB column for expiry yet — noted in comment at line 47).
- Login detail recording is best-effort: wrapped in try/catch; a failure does not block login.
- IP from `RemoteIpAddress` (honours `UseForwardedHeaders()`); UA truncated to 512 chars.

**Problems:** 8-hour expiry is a magic constant with no DB backing; session cannot be invalidated server-side by expiry (only by explicit delete). Low severity.

---

### A5. Auth — AuthCacheKeys (`Services/Auth/AuthCacheKeys.cs`, 7 lines)

Static helper for OTP and send-limit cache keys. The former `WrongAttempts(userName)` key was removed: the attempt counter is now on `member_users` (see A1).

---

### A6. SignupService (`Services/SignupService.cs`, 268 lines)

**Responsibility:** 4-step member signup flow: TIN verify → register → OTP verify → set password.

**Callers:** `SignupController.cs`

**Business rules:**
- TIN verification calls PostgreSQL function `check_tin_signup_status({tin})` via raw SQL (`SqlQueryRaw`). Return codes: 1 = ok; 2–6 = various error states. Function defined in `Persistence/Sql/Functions/check_tin_signup_status.sql`.
- Register: normalises all fields; validates via `ProfileValidator.ValidateSignup`; re-runs TIN gate (same logic, can't drift); checks master username clash; checks duplicate email in `MemberUsers` and `Members`; soft-deletes stale `TemporaryMember` rows for the same email; creates new `TemporaryMember` (the OTP is not saved on it).
- OTP verify: looks up `TemporaryMember` by `GlobalIdentity && !IsDeleted`, checks the code in memory, and grants a 15-minute, single-use ticket. No database write.
- Set password: refused without that ticket; validates password policy; creates `Member` and `MemberUser`; hard-deletes `TemporaryMember`.
- Uses `DateTimeOffset.UtcNow` and `DateTime.UtcNow` directly (not clock abstraction). See SVC-9.

**Queries:** Multiple sequential queries per step; no AsNoTracking on stale-row load (tracked unnecessarily).

**Problems:** `TemporaryMember.Password` and `TemporaryMember.PasswordSalt` fields exist on the entity but are never assigned. See SVC-13.

---

### A7. SubscriptionAccessService (`Services/Subscriptions/SubscriptionAccessService.cs`, 109 lines)

**Responsibility:** Full subscription gate (B01 SQL + B02 HMAC in-memory).

**Callers:** `CusDecSubscriptionScope.ResolveAsync`, `MemberSubscriptionService`, `MemberDashboardService`, `CompanyDashboardService`

**Business rules — CheckAsync (single subscription):**
1. Load subscription with `Include(Company)` — no AsNoTracking (see SVC-8).
2. `MemberId == callerMemberId` — ownership.
3. `MemberSubscriptionStatusEnum == Activate`.
4. `SubscriptionUsability.ExpiryIsCurrent(ExpiryDate, today)` — `ExpiryDate >= today` (Colombo midnight UTC).
5. `Company != null && CompanyStatusEnum == Active && !IsDeleted`.
6. `Key` not empty.
7. `_keyService.Verify(sub)` — HMAC check.
All failures are logged (subscription ID, caller ID, code) but secrets are never logged.

**Business rules — GetUsableAsync (list):**
Applies `SubscriptionUsability.UsableExpression(today)` as SQL filter; then verifies HMAC in memory per row; silently drops rows that fail.

---

### A8. MemberSubscriptionKeyService (`Services/Subscriptions/MemberSubscriptionKeyService.cs`, 159 lines)

**Responsibility:** Generates and verifies the HMAC key stored on `MemberSubscription.Key`.

**Algorithm:**
- HMAC key bytes: `UTF-8(secret + expiryDateStr)` where `expiryDateStr` = Colombo-day string of ExpiryDate ("yyyy-MM-dd").
- Data string: `"{memberId}!{subscriptionId}!{memberSubscriptionId}!{expiryDateStr}!{paidAmount:F2}!{actionType}!{type}"`
- Hash: HMAC-SHA512 of data string under the key bytes; output Base64-encoded.
- Comparison: `CryptographicOperations.FixedTimeEquals` on decoded bytes; invalid Base64 returns false without throwing.
- `PaidAmount` always rendered "F2" (matches numeric(18,2) column) so scale differences don't invalidate keys.

**Registered:** Scoped (stateless — no instance state; Singleton would also work but Scoped is safe).

---

### A9. MemberSubscriptionService (`Services/Subscriptions/MemberSubscriptionService.cs`, 48 lines)

**Responsibility:** Returns the current member's usable subscriptions for the subscription list page.

**Callers:** `MemberController.cs:38` → `GET /api/member/subscriptions`

Delegates to `ISubscriptionAccessService.GetUsableAsync`. Maps to `ActiveSubscriptionDto` (includes `IsAcknowledgementOnly` flag). No direct DB queries.

---

### A10. MemberSubscriptionRequestService (`Services/Subscriptions/MemberSubscriptionRequestService.cs`, 223 lines)

**Responsibility:** Member-side subscription request CRUD.

**Callers:** `MemberController.cs`

**Business rules:**
- Create: validates company exists, checks for duplicate pending request (same member + company + type). Creates request, generates number `SR-{id:D6}`, sends `NotificationType.Info` notification to ALL company members (all CompanyMemberMappings). Uses `DateTimeOffset.UtcNow` (not clock). Three `SaveChangesAsync` calls inside one transaction.
- Cancel: only `Pending` requests can be cancelled.
- Company lookup: `TinNumber.StartsWith(prefix)` where prefix = first 9 chars (or full TIN if shorter). Returns first match (no ordering specified — non-deterministic if TINs are ambiguous).
- Request detail: loads responder name as a separate query if `ResponderId` is set (N+1 potential for lists, though used only on detail view).

---

### A11. MasterSubscriptionRequestService (`Services/Subscriptions/MasterSubscriptionRequestService.cs`, 453 lines)

**Responsibility:** Master-side subscription request management (L1–L7).

**Callers:** `MasterController.cs`

**Shared filter:** All list/detail methods scope to `r.CompanyId ∈ MasterCompanyIds(masterId)` AND `r.MemberId != masterId` (excludes master's own requests from lists). `MasterCompanyIds` is a separate query on `CompanyMemberMappings`.

**Business rules:**
- **L1 list**: filterable by status/requestNumber/email/search/date range (both fromDate AND toDate required for date filter); ordered by `RequestedDateTime DESC, Status ASC`.
- **L2 pending**: delegates to L1 with status = Pending.
- **L3 detail**: loads responder name as extra query if set.
- **L4 reject**: sets status = Rejected, creates notification to member.
- **L5 plans**: if request is master's own (`isSelf`), returns all active plans of any type; otherwise filters to request's subscription type. Returns empty plan list for non-Pending requests.
- **L6 approve**: runs in transaction; two `SaveChangesAsync` inside (first to get subscription ID, second to set number/key/request status/notification). Key generated from stored subscription values to match what `Verify` will re-read. For own request, updates `SubscriptionTypeEnum` on the request to match the chosen plan. Notification to member on approval.
- **L7 self-create**: picks master's first company (ordered by `CompanyId ASC`); creates request with `SubscriptionTypeEnum = Consignee` as placeholder. Number set in second save.

**Queries:** `MasterCompanyIdsAsync` is called at the start of every method — one extra query per request.

---

### A12. MasterSubscriptionService (`Services/Subscriptions/MasterSubscriptionService.cs`, 232 lines)

**Responsibility:** Master-side subscription viewing and deactivation (L9–L11).

**Callers:** `MasterController.cs`

**Business rules:**
- List (L9): scoped by `CompanyMasterMemberId == masterId`; both-dates-inside filter (requires both fromDate AND toDate; both StartDate AND ExpiryDate must be inside the range). Ordered by `ExpiryDate ASC, Status ASC`. `IsActiveForDisplay` badge uses display-only rule (no HMAC).
- Detail (L10): LEFT JOINs Company and SubscriptionRequest; loads status history separately (ordered by CreatedDateTime).
- Deactivate (L11): only `Activate` subscriptions can be deactivated; creates `MemberSubscriptionStatusHistory` row.

---

### A13. CusDecSubscriptionScope (`Services/Cusdec/CusDecSubscriptionScope.cs`, 113 lines)

**Responsibility:** Shared subscription resolution and scoping for CusDec and Container services.

**Callers:** `CusDecService`, `ContainerService`

**Methods:**
- `OwnedSubscriptions()`: IQueryable filtered to `MemberId == currentUser.MemberId`.
- `GetUsableOwnedSubscriptionsAsync(today, ct)`: delegates to `ISubscriptionAccessService.GetUsableAsync`.
- `ResolveAsync`: checks ownership first (1 query), then full gate (2nd query inside `CheckAsync`).
- `CusDecsScopedTo`: declarant → `c.DeclarantCompanyId == sub.CompanyId`; consignee → `c.ConsigneeCompanyId == sub.CompanyId`.
- `ContainerVisibleCusDecsScopedTo`: same + claimed && !disclaimed.
- `ContainersScopedTo`: JOINs `CusDecContainers` with `Include(CusDec)` and applies company/claim/disclaim filters.

---

### A14. CusDecService (`Services/Cusdec/CusDecService.cs`, 951 lines)

**Responsibility:** All CusDec page endpoints (10 endpoints).

**Callers:** `CusDecController.cs`

**Tab rules (column-based, applied in SQL):**
- Tracking/New: `ClaimedById == null && DisclaimedById == null`
- Tracking/In-progress: `ClaimedById != null && DisclaimedById == null && CompletedDateTime == null`
- Completed: `ClaimedById != null && DisclaimedById == null && CompletedDateTime != null`
- Disclaimed: `DisclaimedById != null`

**Business rules per action:**
- **Acknowledge**: idempotent (second acknowledge is no-op); blocked if disclaimed (409).
- **Disclaim**: blocked if `claimed && !disclaimed` (In-progress state → 409); permanent (never overwrites); idempotent re-disclaim.
- **Complete**: blocked if disclaimed (409); blocked if not claimed (409); idempotent; does NOT block if already completed.
- **Reopen**: clears Completed fields if set; no-op if not completed; no extra validity checks.
- Disclaim can be called on a Completed CusDec (no check prevents it).

**Status batch loading (`LoadStatusMapAsync`):** loops per `cusDecId`, executes 2 queries (normal + inspect statuses) with `Take(StatusTopK=20)`. Design is deliberate: TopK per ID rather than bulk JOIN. At page size 4, this is 8 queries minimum. See SVC-6 (resolver loaded multiple times).

**IsExited check (`LoadExitedIdsAsync`):** queries `cus_dec_statuses.status` for `ExitRawStatuses = ["Totally exited", "Cancelled"]`. See **SVC-1** for the correctness concern.

**Queries:** Sort and pagination in SQL; count in SQL; member name lookup in memory per page (batch load, not N+1). Timeline endpoint: loads all doc + inspect status rows; merge + sort in memory; `IsHidden` per row in memory (required because office code is on the parent CusDec, not the status row).

**Date range filter:** Colombo-day boundaries via `ColomboStartUtc(DateOnly d)` converted to UTC. CONFIRMED consistent.

---

### A15. ContainerService (`Services/Cusdec/ContainerService.cs`, 325 lines)

**Responsibility:** Container list, detail, and status history (3 endpoints).

**Callers:** `ContainerController.cs`

**Gate:** Always blocks `OnlyForAcknowledgement` subscriptions (403) before data access.

**Business rules:**
- Container visibility: parent CusDec must be claimed && !disclaimed (Completed CusDecs included).
- Status history: loads all rows for one container in SQL (no limit), sorts newest-first. `IsHidden` applied in memory (from `ContainerStatusResolver`). Current status = first visible row.
- `ContainerStatusResolver` is loaded per request (see SVC-6).

---

### A16. AsycudaStatusResolver (`Services/AsycudaStatusResolver.cs`, 92 lines)

**Responsibility:** In-memory lookup from (ASYCUDA raw status, office code) → (CDNS status, IsShow).

**Loaded by:** `LoadAsync` — queries all `cus_dec_status_mappings`. Loaded fresh per usage (no request-scoped caching). See SVC-6.

**Resolution order:** office-specific mapping wins over default; unmapped code = visible, returned as-is.

**`DefaultHiddenAsycudaCodes`:** Set of codes that are safe to pre-filter in SQL before `Take(TopK)`: hidden by default mapping AND not visible in any office-specific mapping. Used in `LoadStatusMapAsync` and timeline endpoint.

---

### A17. ContainerStatusResolver (`Services/Cusdec/ContainerStatusResolver.cs`, 81 lines)

**Responsibility:** In-memory lookup from (asycuda_status_key, asycuda_description_key) → (CDNS status, IsShow).

**Loaded by:** `LoadAsync` — queries all `container_status_mappings`. Loaded fresh per usage. Keys are computed columns `lower(btrim(asycuda_status))` / `lower(btrim(asycuda_description))`.

**Normalisation:** `Trim(' ').ToLowerInvariant()` matches PostgreSQL `btrim` + `lower` exactly.

---

### A18. ColomboBusinessClock (`Services/ColomboBusinessClock.cs`, 26 lines)

**Responsibility:** Production clock implementation using Asia/Colombo (UTC+05:30, no DST).

- `Now()` → `DateTimeOffset.UtcNow` (UTC, offset=0).
- `StartOfToday()` → Colombo midnight of today, returned as UTC (offset=0, safe for Npgsql).

Registered as Singleton. CONFIRMED consistent with Npgsql requirement.

---

### A19. MemberDashboardService (`Services/Dashboard/MemberDashboardService.cs`, 99 lines)

**Responsibility:** Member home dashboard summary.

**Callers:** `MemberController.cs:29` and `:33`

**Data loaded:**
1. All member subscriptions (status + expiry only) → `SubscriptionCounts`.
2. All member requests (status only) → pending count.
3. All usable subscriptions (access gate) → scopes for visible CusDecs.
4. `DashboardSupport.LoadVisibleCusDecsAsync` → all visible CusDecs with statuses (see SVC-2).
5. Top-5 recent notifications.

**Dashboard numbers (exact formulas):**
- `Subscriptions.Pending`: `requestStatuses.Count(s == Pending)`
- `Subscriptions.Active`: `subs.Count(IsActiveForDisplay)` = `statusEnum == Activate AND ExpiryDate >= today`
- `Subscriptions.Expired`: `subs.Count(IsExpiredForDisplay)` = `statusEnum == Expired OR (ExpiryDate != null AND ExpiryDate < today)`
- `CusDecs.Total`: count of all visible CusDecs
- `CusDecs.Processing`: Total − Exited − Cancelled
- `CusDecs.Exited`: count where current CDNS status == "Totally exited"
- `CusDecs.Cancelled`: count where current CDNS status == "Cancelled"
- `MonthlyCompleted`: count of exited declarations per Colombo month in current year
- `Weekly`: 4 rolling 7-day windows (oldest first) ending today (Colombo), count by registration date
- `WeeklyAverage`: `Math.Round(weekly.Select(w.Registered).Average(), 2)`
- `Clearances.TotalExited`: same as CusDecs.Exited
- `Clearances.AvgClearanceHours`: mean of (exit-timestamp − first-status-timestamp) in hours for exited declarations; null if no qualifying pair
- `NearestExpiry`: first usable subscription by ExpiryDate ASC; days = ceiling/round arithmetic against Now()
- `RecentNotifications`: 5 newest non-deleted notifications

---

### A20. CompanyDashboardService (`Services/Dashboard/CompanyDashboardService.cs`, 119 lines)

**Responsibility:** Company-master home dashboard.

**Callers:** `CompanyController.cs:19` and `:23`

Same calculation formulas as MemberDashboard with these scope differences:
- `Subscriptions`: across ALL companies the master administers (from `CompanyMemberMappings`).
- Pending requests: excludes master's own (`r.MemberId != masterId`).
- Active/Expired: ALL company subscriptions (not filtered through usable gate), so deactivated/key-invalid subscriptions count in the display totals.
- CusDec visibility: based on usable subscriptions' company TINs.

**Additional tile (Master-only):**
- `PaymentSummary`: sums from `cus_dec_payment_summaries` where `DeclarantTinNumber.Substring(0,9)` or `ConsigneeTinNumber.Substring(0,9)` matches a company key. See note on potential Substring mismatch for short TINs in SVC findings.

---

### A21. DashboardSupport (`Services/Dashboard/DashboardSupport.cs`, 88 lines)

**Responsibility:** Shared data-loading utilities for both dashboard services.

**`Key(tin)`:** Returns first 9 chars of TIN, or the full TIN if shorter.

**`LoadVisibleCusDecsAsync`:** Loads all CusDecs matching any scope's TIN prefix on the correct side, with an inline `db.CusDecStatuses.Where(s => s.CusDecId == c.CusDecId).ToList()` inside the `.Select()`. **See SVC-2** — this generates a correlated subquery or N+1 against the status table, loading the entire status history for every visible declaration into memory on every dashboard call. No paging, no Take, no AsNoTracking.

**`LoadRecentNotificationsAsync`:** Top-5 by `NotificationDateTime DESC`. No tiebreaker.

**`UnreadNotificationCountAsync`:** `CountAsync` of `!IsDeleted && !IsSeen`.

---

### A22. DashboardCalculator (`Application/Feature/Dashboard/DashboardCalculator.cs`, 170 lines)

**Responsibility:** Pure, database-free dashboard count rules.

**Current status rule:** Event with highest `Sequence` (nullable — `null` treated as `int.MinValue`), then highest `At` timestamp. `DashboardCalculator.cs:26-33`.

**ExitedStatus = `"Totally exited"`; CancelledStatus = `"Cancelled"`** — these are CDNS-mapped labels, not raw ASYCUDA codes. In `DashboardCalculator` they are compared against resolved `CdnsStatus` values (correct). In `CusDecService.ExitRawStatuses` they are compared against raw `s.Status` from the DB (see SVC-1).

---

### A23. NotificationService (`Services/Notifications/NotificationService.cs`, 79 lines)

**Responsibility:** Notification list and mark-all-read.

**Callers:** `MemberNotificationsController.cs`

- Get: paged (1–50); ordered by `NotificationDateTime DESC, IsSeen ASC`. **No ID tiebreaker** — pagination unstable when timestamps collide. See SVC-10.
- MarkAllRead: loads all unseen rows into memory, stamps `IsSeen = true` and `SeenDateTime = clock.Now()` only on previously unseen rows (does not re-stamp already-seen rows).

---

### A24. SupportContentCache + SupportService (`Services/Support/`, 57 lines total)

**Responsibility:** Static support tree from JSON files on disk.

- `SupportContentCache` (Singleton): `Lazy<ChatNode>` per portal type; files read from `ContentRootPath/Support/member_support.json` and `master_member_support.json`.
- `SupportService` (Scoped): delegates to cache based on `ICurrentUser.MemberType`.
- Files not found → `File.ReadAllText` throws `FileNotFoundException` on first access (no graceful fallback).

---

### A25. ProfileService (`Services/Profile/ProfileService.cs`, 240 lines)

**Responsibility:** Profile get, change password, change notification email, upload/delete/get photo.

**Callers:** `MemberProfileController.cs`

**Business rules:**
- Password change: respects the same lockout as login (same attempt counter on `member_users`, reserved before the current password is checked). The counter is cleared in the same save as the new password. On success, invalidates OTHER sessions (keeps current session by `session_id` cookie). Three separate queries + saves.
- Sign-in code: turning it on needs the current password and an emailed code (own key, same rules as the other codes); turning it off needs the current password. Password checks use the login attempts. Logs `LoginOtpEnabled`, `LoginOtpDisabled` or `LoginOtpChangeFailed`.
- Notification email: `MailAddress` parsing for format validation; `null` clears (falls back to account email).
- Upload photo: magic-number detection (`ImageSniffer.Detect`); 2 MB limit; write new file → update DB → delete old file (safe ordering).
- `NotificationEmailResolver.Resolve`: notification email > account email > username.

---

### A26. FileSystemProfileImageStorage (`Services/Profile/FileSystemProfileImageStorage.cs`, 74 lines)

**Responsibility:** Singleton filesystem store for profile images.

**Path traversal protection:** `ResolveInside` checks `fileName` for `/`, `\`, `..` before path resolution, then verifies the resolved path starts with the folder root.
**Managed-file check:** Pattern `^{memberId}_[0-9a-fA-F]{32}\.(jpg|png|webp)$` — only manages files it created.

---

### A27. ImageSniffer (`Services/Profile/ImageSniffer.cs`, 39 lines)

**Responsibility:** Magic-number type detection (JPEG, PNG, WEBP). No EXIF stripping. Content-type lookup.

---

### A28. AsycudaSyncService (`ExternalServices/AsycudaSyncService.cs`, 200 lines)

**Responsibility:** Oracle reader — fetches changed CusDec headers from ASYCUDA.

**Callers:** `Worker.cs`

**Query:** Joins `awunadm.sad_general_Segment` with `awunadm.UN_ASYBRK_TRACK` / `awunadm.UN_ASYBRK_IED` where `BINDER_ID = 'B_asysad'`. Date range is `Colombo` local time (ASYCUDA dates are Colombo). Paginated: `OFFSET n ROWS FETCH NEXT 3000 ROWS ONLY`. Fetches only until `rowsThisPage < 3000`.

**Intentionally null fields (confirmed in comments at lines 158–175):**
- `DeclarantCompanyName`: legacy never assigned from Oracle sync.
- `BlNumber`, `NoOfItems`, `Exporter`: real columns, never assigned from Oracle.

**TIN assignment:** `Consignee_TIN` falls back to `Exporter_TIN` if empty.
**Date conversion:** Oracle `DATE` values treated as Colombo local → converted to UTC via `SriLankaTime.FromColomboToUtc`.
**Error handling:** Per-row mapping errors caught and logged; row skipped; sync continues.
**Cancellation:** `CancellationToken` passed to `connection.OpenAsync` and `reader.ReadAsync`.

---

### A29. EregService, FakeEregService + ClosedEregService (`ExternalServices/`)

- **EregService** (outside Development, when configured): one signed POST, 10-second timeout, no retries. Only `true` and `false` judge the password.
- **FakeEregService** (Development only): accepts only `Ereg:FakeValidPassword`; there is no default.
- **ClosedEregService** (outside Development, when not configured): throws `EregUnavailableException`, logs `LogError`. See **SVC-6** (resolved).

---

### A30. CusDecSyncProcessor (`Sync/CusDecSyncProcessor.cs`, 116 lines)

**Responsibility:** Upserts CusDec header rows into PostgreSQL.

**Callers:** `Worker.RunSyncCycleAsync`

**Algorithm:**
1. Load all `Companies` as `AsNoTracking` into a `Dictionary<string, int>` (TinNumber → CompanyId). First match wins (matches legacy TOP(1) semantics).
2. Load all existing `CusDecs` for the batch's external IDs in one query → dictionary.
3. For each row: if existing → update 6 fields (ReleaseDate, 2 company IDs, 3 names, `LastSyncDateTime`). If new → `_db.CusDecs.Add(...)`.
4. Single `SaveChangesAsync` for the whole batch.

**Tables written:** `cus_dec` only.
**Tables synced but NOT written:** All child tables. See SVC-5.

**Idempotency:** The unique index on `cus_dec_external_system_number` would prevent duplicate inserts; the dictionary lookup prevents EF from adding a second tracked entity for the same ID. Re-running a window re-updates the 6 mutable fields (idempotent for those fields).

**TIN truncation:** `tin.Length > 9 ? tin.Substring(0, 9) : tin` at `:114`.

---

### A31. Worker (`Cdns.Worker/Worker.cs`, 97 lines)

**Responsibility:** Background service; runs `CusDecSyncProcessor` every 10 minutes.

**Scheduling:** `Task.Delay(TimeSpan.FromMinutes(10), stoppingToken)` — no drift handling (cycle time + delay).
**Watermark:** `task_schedule_app_details` row keyed by fixed GUID `3f2a9c1e-6b7d-4e3a-9f0a-5d8c4b1e2a77`. Created on first run if absent. `LastRunDateTime` advanced only on success; first run falls back to 26 hours ago.
**Scope:** New DI scope per cycle (CdnsDbContext is Scoped).
**Cancellation:** `OperationCanceledException` during delay caught and loop exits cleanly. `OperationCanceledException` during sync cycle caught and treated as non-failure (watermark not marked failed).
**Error recording:** `appDetail.Errors` truncated to `varchar(4000)` by EF config; `ex.ToString()` for full trace.

---

### A32. MailService (`Email/MailService.cs`)

Sends email over SMTP. It replaced the `LoggingEmailService` stub on 11 Dec 2026. In Development it prints the code of a code email before sending, and counts that email as sent even if SMTP is off or fails. Elsewhere the code is never logged and a failed email is a failure.

---

### A33. Pbkdf2PasswordHasher (`Security/Pbkdf2PasswordHasher.cs`, 26 lines)

PBKDF2-SHA1, 100,000 iterations, 34-byte salt, 64-byte key — matches legacy `SimpleCrypto.NetCore` parameters so migrated members can still log in. Comparison uses `CryptographicOperations.FixedTimeEquals`.

---

### A34. UtcDateTimeOffsetInterceptor + UtcDateTimeOffsetCommandInterceptor (`Persistence/`, 44 + 77 lines)

Both registered as Singleton. `UtcDateTimeOffsetInterceptor`: normalises `DateTimeOffset` *properties* on Added/Modified entities before SaveChanges. `UtcDateTimeOffsetCommandInterceptor`: normalises `DateTimeOffset` *command parameters* before every query. Both are safety nets for Npgsql's "only offset 0 is supported" restriction.

---

## Section B — Business Rule Cross-Reference

### B1. Usable / Active Subscription

| Site | Rule | File:line | Notes |
|------|------|-----------|-------|
| SQL expression (without owner) | `statusEnum == Activate AND ExpiryDate != null AND ExpiryDate >= today AND Company != null AND CompanyStatusEnum == Active AND !Company.IsDeleted` | `SubscriptionUsability.cs:32-37` | Used by access service and dashboard |
| SQL expression (with owner) | Same + `MemberId == ownerMemberId` | `SubscriptionUsability.cs:43-49` | Available but not currently called |
| In-memory counterpart | Byte-for-byte equivalent of above (without owner) | `SubscriptionUsability.cs:56-61` | — |
| CheckAsync gate | Above + HMAC verify | `SubscriptionAccessService.cs:38-66` | Full gate |
| GetUsableAsync | SQL expr + HMAC in-memory | `SubscriptionAccessService.cs:69-96` | Drops silently on HMAC fail |
| Display "Active" badge | `statusEnum == Activate AND ExpiryDate >= today` | `SubscriptionUsability.cs:70-72` | No company/HMAC |
| Display "Expired" badge | `statusEnum == Expired OR (ExpiryDate != null AND ExpiryDate < today)` | `SubscriptionUsability.cs:79-81` | Inverse of ExpiryIsCurrent |

**All copies agree.** CONFIRMED.

---

### B2. Subscription Expiry and Lifetime

- Computed at Colombo midnight: `SubscriptionExpiry.ComputeExpiryDate` takes Colombo midnight of `startDate`'s day, adds `noOfActiveDuration` in the given `durationTypeEnum` (Days/Months/Years); Lifetime = +500 years. Throws on unknown type. `SubscriptionExpiry.cs:20-45`.
- Stored as UTC in `member_subscriptions.expiry_date` (`.ToUniversalTime()` applied at `MasterSubscriptionRequestService.cs:255`).
- Today boundary: `IBusinessClock.StartOfToday()` = Colombo midnight as UTC, used as the >= comparator.
- `ExpiryIsCurrent(expiryDate, today)` = `expiryDate >= today` — same boundary shared by all badge and gate checks. CONFIRMED consistent.

---

### B3. Subscription Key (HMAC) Creation and Verification

**Single definition in `MemberSubscriptionKeyService`.**

- Data string: `"{memberId}!{subscriptionId}!{memberSubscriptionId}!{expiryDateColomboDayStr}!{paidAmount:F2}!{actionTypeEnum}!{typeEnum}"`
- HMAC key: `UTF-8(secret + expiryDateColomboDayStr)` (binds the key to the expiry date as a secondary factor)
- Hash: HMAC-SHA512, Base64-encoded
- Verify: `FixedTimeEquals` on decoded bytes; invalid Base64 returns false
- `PaidAmount` always "F2" to match `numeric(18,2)` column scale

**Where generated:** `MasterSubscriptionRequestService.ApproveRequestAsync:280` — after first `SaveChangesAsync` to obtain `MemberSubscriptionId`. Then second save commits the key.

**Where verified:** `SubscriptionAccessService.CheckAsync:63` and `GetUsableAsync:88`.

**PaidAmount note:** `PaidAmount` is initialized to `0m` on approval (line 258). The HMAC is computed over `PaidAmount = 0`. If payment is recorded later and `PaidAmount` is updated, the HMAC must be regenerated; `/api/dev/subscriptions/rekey` exists for this. CONFIRMED design.

---

### B4. Exited / Cancelled / Current CusDec Status

| Use site | Method | Against | File:line |
|----------|--------|---------|-----------|
| Dashboard IsExited | `DashboardCalculator.IsExited(cusDec)` | Resolved CDNS label `"Totally exited"` | `DashboardCalculator.cs:35-36` |
| Dashboard IsCancelled | `DashboardCalculator.IsCancelled(cusDec)` | Resolved CDNS label `"Cancelled"` | `DashboardCalculator.cs:38-39` |
| CusDec list IsExited badge | `LoadExitedIdsAsync` | Raw `s.Status` from `cus_dec_statuses` | `CusDecService.cs:730-757` |

**Discrepancy (SVC-1):** `LoadExitedIdsAsync` compares `s.Status` (raw ASYCUDA codes stored in `cus_dec_statuses.status`) against `DashboardCalculator.ExitedStatus = "Totally exited"` and `CancelledStatus = "Cancelled"`. These constants are CDNS-mapped labels, not raw ASYCUDA codes. The comment at line 730 says "Raw ASYCUDA status strings" but the values are CDNS labels. Unless the mapping table maps the ASYCUDA codes to identical strings (identity mapping for these two codes), the IsExited badge on the CusDec list page will never fire correctly. **SUSPECTED** — requires mapping table data to confirm. See SVC-1.

**Current status resolution:** Highest `Sequence` (null = int.MinValue), then highest `At` timestamp. `DashboardCalculator.cs:27-33`.

---

### B5. CusDec Visibility (Declarant vs Consignee)

| Scope | Rule | File:line |
|-------|------|-----------|
| CusDec workspace (all tabs) | `c.DeclarantCompanyId == sub.CompanyId` or `c.ConsigneeCompanyId == sub.CompanyId` | `CusDecSubscriptionScope.cs:65-68` |
| Container-visible CusDecs | Above + `ClaimedById != null AND DisclaimedById == null` | `CusDecSubscriptionScope.cs:75-84` |
| Containers scope | Above, via `Include(CusDec)` | `CusDecSubscriptionScope.cs:91-109` |
| Dashboard | `DeclarantTinNumber.Substring(0,9)` or `ConsigneeTinNumber.Substring(0,9)` matches usable subscription's company key | `DashboardSupport.cs:48-49` |

Dashboard uses TIN-prefix matching rather than CompanyId matching (legacy behaviour). The two scoping strategies are conceptually the same but technically different: a CusDec may have a CompanyId link but a TIN mismatch or vice versa.

---

### B6. TIN Matching

| Use | Rule | File:line |
|-----|------|-----------|
| Signup TIN gate | PostgreSQL `check_tin_signup_status(tin)` function | `SignupService.cs:36-39` |
| Company lookup | `TinNumber.StartsWith(prefix)` where prefix = `tin[..9]` or full if < 9 chars | `MemberSubscriptionRequestService.cs:111-115` |
| Dashboard/payments | `TinNumber.Substring(0, 9)` in EF (SQL `substring(tin from 1 for 9)`) | `DashboardSupport.cs:48`, `CompanyDashboardService.cs:104` |
| Sync processor | `tin.Length > 9 ? tin.Substring(0, 9) : tin` | `CusDecSyncProcessor.cs:114` |

Short-TIN risk: `Substring(0, 9)` in LINQ-to-EF (SQL substring) returns the full string for TINs shorter than 9 chars. The `Key()` function (`DashboardSupport.cs:19-20`) also returns the full short TIN. So short TINs ARE consistently handled. CONFIRMED consistent.

---

### B7. Acknowledge / Disclaim / Complete / Reopen

**All in `CusDecService.cs`:**

| Action | Pre-condition checks | Effect | Idempotent |
|--------|---------------------|--------|-----------|
| Acknowledge | Disclaimed → 409. Not disclaimed, not claimed → claims. Already claimed → no-op. | Sets ClaimedById + DateTime | Yes |
| Disclaim | Claimed && !disclaimed → 409 (can't disclaim In-progress). Already disclaimed → no-op. | Sets DisclaimedById + DateTime; permanent | Yes |
| Complete | Disclaimed → 409. Not claimed → 409. | Sets CompletedById + DateTime | Yes (no-op if already completed) |
| Reopen | None (no checks beyond subscription access) | Clears CompletedById + DateTime | Yes (no-op if not completed) |

**Edge case:** Disclaim is blocked in In-progress state but allowed on Completed state (no check for `completedAt`). A user can Acknowledge → Complete → Disclaim.

---

### B8. Dashboard Numbers (exact formulas)

Covered in A19 (Member) and A20 (Company). Both delegate to `DashboardCalculator` after `DashboardSupport.LoadVisibleCusDecsAsync`. Key formulas:

- **CusDec.Processing** = Total − Exited − Cancelled (always sums to Total)
- **MonthlyCompleted** uses Colombo year/month of exit timestamp (via `SriLankaTime.ToColombo`)
- **Weekly** uses Colombo day of `RegisteredAt` (`c.RegistrationDate`)
- **Clearances.AvgClearanceHours** = mean of (exit-event-At − first-event-At).TotalHours for exited declarations; null if zero qualifying pairs

---

### B9. Container Visibility and Status

- **Visible**: parent CusDec must be claimed (`ClaimedById != null`) AND not disclaimed (`DisclaimedById == null`). Completed CusDecs are included.
- **Blocked**: `OnlyForAcknowledgement` subscription type → 403 on all 3 container endpoints.
- **Current status**: first visible (IsHidden=false) row in `cus_dec_container_statuses` ordered newest-first (in-memory after full load of container's rows).

---

### B10. Notification Read State

- Unread: `IsSeen = false`. Marked via `MarkAllReadAsync` only (no per-notification mark endpoint).
- `SeenDateTime` stamped only when transitioning from unseen → seen (not re-stamped on second mark-all-read).
- Unread count: `CountAsync(!IsDeleted && !IsSeen)` per member.
- Portal layout polls unread count via `/api/{portal}/notifications/unread-count`.

---

### B11. Time Zone and Date Boundaries

**All times stored as UTC.** Two interceptors guard against accidental non-UTC values reaching Npgsql.

| Site | Direction | Method | File:line |
|------|-----------|--------|-----------|
| Today boundary | UTC of Colombo midnight | `ColomboBusinessClock.StartOfToday()` | `ColomboBusinessClock.cs:17-24` |
| Dashboard calendar | UTC → Colombo day | `SriLankaTime.ToColombo(utc)` | `SriLankaTime.cs:40-42` |
| Oracle sync dates | Colombo → UTC | `SriLankaTime.FromColomboToUtc(local)` | `SriLankaTime.cs:22-27` |
| CusDec date range filter | Colombo day → UTC boundary | `CusDecService.ColomboStartUtc(DateOnly)` | `CusDecService.cs:925-929` |
| Subscription expiry compute | Colombo midnight | `SubscriptionExpiry.ComputeExpiryDate` | `SubscriptionExpiry.cs:25-44` |
| HMAC expiry string | Colombo day string | `MemberSubscriptionKeyService.ToColomboDayString` | `MemberSubscriptionKeyService.cs:154-158` |

**All consistent.** CONFIRMED.

---

## Section C — Query Quality

### SVC-C1 — `DashboardSupport.LoadVisibleCusDecsAsync` — inline correlated subquery (High)

**File:** `DashboardSupport.cs:51-70`

```csharp
var rows = await db.CusDecs
    .Where(c => ...)
    .Select(c => new {
        ...,
        Statuses = db.CusDecStatuses
            .Where(s => s.CusDecId == c.CusDecId)
            .Select(s => new { s.Status, s.StatusDateTime, s.CusDecStatusNumber })
            .ToList(),   // ← inline collection query
    })
    .ToListAsync(ct);
```

EF Core translates inner `.ToList()` within `.Select()` as a correlated subquery (SQL LATERAL JOIN in PostgreSQL) or N+1 depending on version. For a company with 10,000 visible CusDecs, every dashboard request loads ALL their status rows into memory — no limit, no Take, no paging. Statuses table may have 34,000+ rows per single CusDec (noted in `CusDecService.cs:684`). No `AsNoTracking()` on this query.

---

### SVC-C2 — `AsycudaStatusResolver.LoadAsync` called multiple times per request (Medium)

**File:** `CusDecService.cs:211`, `:381`, `:498`, `:803`; `DashboardSupport.cs:62`

`AsycudaStatusResolver.LoadAsync` and `ContainerStatusResolver.LoadAsync` each issue a full table scan of the mapping tables. In `CusDecService`, action methods (acknowledge, disclaim, complete, reopen) call `BuildSingleItemAsync` after the mutation, which calls `LoadAsync` a second time. No request-scoped caching.

---

### SVC-C3 — `LoadStatusMapAsync` N×2 queries (Low — by design)

**File:** `CusDecService.cs:694-725`

Loops per `cusDecId`, executes 2 queries per ID (`CusDecStatuses` + `CusDecInspectStatuses`) with `Take(StatusTopK=20)`. At page size 4, this is 8 queries minimum. Comment at `:682` explains the trade-off (TopK semantics). Acceptable but noted.

---

### SVC-C4 — `SubscriptionAccessService.CheckAsync` without AsNoTracking (Low)

**File:** `SubscriptionAccessService.cs:38-41`

```csharp
var sub = await _db.MemberSubscriptions
    .Include(s => s.Company)
    .FirstOrDefaultAsync(...);
```

Read-only gate; entity tracked unnecessarily. Add `.AsNoTracking()`.

---

### SVC-C5 — `NotificationService.GetNotificationsAsync` — unstable pagination (Medium)

**File:** `NotificationService.cs:38-39`

Sort key: `NotificationDateTime DESC, IsSeen ASC`. No ID tiebreaker. When two notifications share the same timestamp and seen state, page boundaries are non-deterministic.

---

### SVC-C6 — `MasterSubscriptionRequestService.GetRequestAsync` — extra responder name query (Low)

**File:** `MasterSubscriptionRequestService.cs:86-93`

Responder name fetched as a separate query on detail view. Tolerable on a detail page (not a list), but could be a JOIN.

---

### SVC-C7 — Dashboard loads all subscriptions without AsNoTracking (Low)

**Files:** `MemberDashboardService.cs:43`, `CompanyDashboardService.cs:54-57`

Subscriptions loaded for display counts are tracked unnecessarily. Add `.AsNoTracking()`.

---

### SVC-C8 — `Company.TinNumber` has no unique index (Medium)

**File:** `CompanyConfiguration.cs`

`TinNumber` has `IsRequired` and `HasMaxLength(50)` but no unique index. `CusDecSyncProcessor.cs:38` loads all companies and uses "first match wins" semantics, acknowledging legacy `TOP(1)` ambiguity. Duplicate TINs would cause non-deterministic company-to-CusDec associations.

---

### SVC-C9 — `MasterSubscriptionService.GetSubscriptionsAsync` — no index on `CompanyMasterMemberId` (Medium)

**Files:** `MasterSubscriptionService.cs:46-48`, `MemberSubscriptionConfiguration.cs`

`WHERE s.CompanyMasterMemberId == masterId` has no configured index. For companies with many subscriptions, subscription list queries will sequential-scan `member_subscriptions`. See SVC-7.

---

## Section D — Data Model

### D1. Entity Summary

| Entity | PK | Type | Key Config | Delete Behaviour (inbound) |
|--------|-----|------|-----------|---------------------------|
| `Member` | `MemberId` | bigserial | Global filter `!IsDeleted`; unique partial index on `Email` where `!IsDeleted` | — |
| `MemberUser` | `MemberId` (shared with Member) | — | `ValueGeneratedNever`; unique index on `UserName` (citext); global filter `!Member.IsDeleted` | Restrict from Member |
| `MemberLoginSession` | `MemberLoginSessionId` | identity | Unique index on `SessionId`; global filter `!Member.IsDeleted` | Restrict from Member |
| `MemberUserLoginDetail` | `MemberUserLoginDetailId` | identity | Global filter `!Member.IsDeleted` | Restrict from Member |
| `MemberActivityLog` | `MemberActivityLogId` | identity | Nullable FK to Member; no query filter | Restrict from Member |
| `TemporaryMember` | `TemporaryMemberId` | identity | No index on Email | — |
| `MemberNotification` | `MemberNotificationId` | identity | Index on `(MemberId, IsDeleted, IsSeen, NotificationDateTime)`; global filter `!Member.IsDeleted` | Restrict from Member; Restrict from CusDec |
| `Company` | `CompanyId` | identity | No unique index on `TinNumber` (see SVC-C8) | — |
| `CompanyStatusDetail` | `CompanyStatusDetailId` | identity | — | Cascade from Company |
| `CompanyMemberMapping` | `CompanyMemberMappingId` | identity | Unique `(CompanyId, MemberId)` | Cascade from Company; Restrict from Member |
| `Subscription` | `SubscriptionId` | identity | — | — |
| `SubscriptionRequest` | `SubscriptionRequestId` | identity | UUID default; `IsDeleted` column | Restrict from Member; **SetNull from Company** |
| `MemberSubscription` | `MemberSubscriptionId` | identity | — | **Cascade from Member; Cascade from Subscription**; Restrict from SubscriptionRequest; Restrict from Company |
| `MemberSubscriptionStatusHistory` | `MemberSubscriptionStatusHistoryId` | identity | — | Cascade from MemberSubscription; Restrict from Member (MasterMember); Restrict from Employee |
| `CusDec` | `CusDecId` | bigserial | Unique on `CusDecExternalSystemNumber`; 8 partial indexes for tab queries | Restrict from Company (both FKs) |
| `CusDecStatus` | `CusDecStatusId` | identity | Unique `(ExternalSystemNumber, CusDecStatusNumber, CusDecExternalSystemNumber, TableName)`; index `(CusDecId, StatusDateTime)` | Restrict from CusDec |
| `CusDecInspectStatus` | `CusDecInspectStatusId` | identity | Unique `(ExternalSystemNumber, CusDecExternalSystemNumber, TableName, Status)`; index `(CusDecId, StatusDateTime)` | Restrict from CusDec |
| `CusDecContainer` | `CusDecContainerId` | identity | Unique `(CusDecExternalSystemNumber, ContainerKey)` | Restrict from CusDec |
| `CusDecContainerStatus` | `CusDecContainerStatusId` | identity | Unique `(ExternalSystemNumber, ContainerStatusNumber)`; index `(CusDecContainerId, StatusDateTime)` | Restrict from CusDecContainer |
| `CusDecItem` | `CusDecItemId` | identity | Unique `(CusDecExternalSystemNumber, CusDecItemNumber)` | Restrict from CusDec |
| `CusDecTax` | `CusDecTaxId` | identity | Unique `(CusDecExternalSystemNumber, ItemNumber, TaxRank)` | Restrict from CusDec |
| `CusDecInspection` | `CusDecInspectionId` | identity | Unique `(CusDecExternalSystemNumber, InspectionInstanceId, KeyFrdNumber)` | Restrict from CusDec |
| `CusDecInspectionSectionTab` | `CusDecInspectionSectionTabId` | identity | Unique `(CusDecExternalSystemNumber, InsTabExternalSystemNumber, KeySecNumber)` | Restrict from CusDec |
| `CusDecPaymentSummary` | `CusDecPaymentSummaryId` | identity | Unique `(DeclarantTinNumber, ConsigneeTinNumber)` | — |
| `CusDecStatusMapping` | `CusDecStatusMappingId` | identity | No unique index on `(AsycudaStatus, OfficeCode)` | — |
| `ContainerStatusMapping` | `ContainerStatusMappingId` | identity | Unique `(AsycudaStatusKey, AsycudaDescriptionKey)` (computed columns) | — |
| `TaskScheduleAppDetail` | `TaskScheduleAppDetailId` | identity | — | — |
| `MemberLoginSession.Key` | — | text | Never set | — |

---

### D2. Tables Nothing Reads or Writes (CONFIRMED)

The following DbSet entries have no corresponding service code that queries or modifies them. Searched `grep -rn "\.{DbSetName}"` across all service files.

| Table / DbSet | Status |
|---------------|--------|
| `SystemSerial` | Schema exists; no service reads or writes |
| `SystemActivityLog` | Schema exists; no service reads or writes |
| `SystemErrorLog` | Schema exists; no service reads or writes |
| `SmtpMailSetting` | Schema exists; no service reads or writes |
| `MemberActivityLog` | **Corrected 24 Dec 2026:** in use. `MemberActivityLogger` writes account events; `MasterMemberService` reads them |
| `LoginUserActivity` (AdminPortal) | Schema exists; no service reads or writes |
| `CustomerSupportTicket` | Schema exists; no service reads or writes |
| `CusDecReadyToProcessSetting` | Schema exists; no service reads or writes |
| `ReadyToProcessConsignee` | Schema exists; no service reads or writes |
| `CusDecInspectionMapping` | Schema exists; no service reads or writes |
| `CusDecInspectionSectionTabStatusMapping` | Schema exists; no service reads or writes |
| `OfficeCode` | Schema exists; referenced by FK in `CusDecReadyToProcessSetting`; no service queries it |
| `CompanyStatusDetail` | Schema exists; no service writes |
| All AdminPortal tables (User, Employee, Group, Module, Menu, MenuItem, MenuItemFunction, AccessControl, Department, UserGroupMapping) | Schema exists; no service reads or writes any of them |

---

### D3. Visible Mismatches

**D3-a. `TemporaryMember.Password` and `.PasswordSalt` — dead entity fields** (CONFIRMED)

`TemporaryMember.cs:21-22` declares `Password` and `PasswordSalt`. `SignupService` never assigns them; it creates a `MemberUser` with the hashed password on `SetPasswordAsync`. These properties map to real DB columns but are always null.

**D3-b. `MemberLoginSession.Key` — dead entity field** (CONFIRMED)

`MemberLoginSession.cs:14` has `Key`. `MemberLoginSessionIssuer.IssueAsync` never assigns it. Configuration maps it to a text column. Always null.

**D3-c. `MemberNotification.CusDecId` FK is configured but never assigned** (CONFIRMED)

`MemberNotificationConfiguration.cs:34-38` configures a Restrict FK to `CusDec`. No notification creation in any service assigns `CusDecId`. The FK is harmless (Restrict on null is fine) but misleading.

**D3-d. `MemberSubscription.CompanyMasterMemberId` — no EF FK or index** (CONFIRMED)

`MemberSubscriptionConfiguration.cs` configures FKs to Member, Subscription, SubscriptionRequest, Company — but NOT to `CompanyMasterMemberId`. This is a plain `long` with no FK constraint and no index. `MasterSubscriptionService` and `MasterSubscriptionRequestService` filter by `s.CompanyMasterMemberId == masterId` without an index. See SVC-7.

**D3-e. `SubscriptionRequest.CompanyId` FK uses `SetNull` but Company has only soft-delete** (CONFIRMED)

`SubscriptionRequestConfiguration.cs:50`: `OnDelete(DeleteBehavior.SetNull)`. All other inbound FKs on Company use Restrict or Cascade. No hard-delete endpoint for Company exists in the codebase; the inconsistency is currently benign but surprising.

**D3-f. `CusDecStatusMapping` has no unique constraint on `(AsycudaStatus, OfficeCode)`** (CONFIRMED)

`CusDecStatusMappingConfiguration.cs` defines no unique index. Duplicate `(AsycudaStatus, OfficeCode)` pairs would cause `AsycudaStatusResolver._default` or `_byOffice` to silently pick the last-inserted row (last-write-wins in the resolver loop). `ContainerStatusMapping` has the unique constraint (via computed key columns); this table does not.

**D3-g. `Subscription.Amount` is `numeric(18,4)` but `MemberSubscription.SubscriptionAmount` is `numeric(18,2)`** (CONFIRMED)

`SubscriptionConfiguration.cs:25` and `MemberSubscriptionConfiguration.cs:19`. Explicit rounding (`MidpointRounding.AwayFromZero`) applied at approval (`MasterSubscriptionRequestService.cs:263`). Design is correct but the precision difference should be documented.

**D3-h. `Member.Email` is `IsRequired()` in EF config but nullable in entity** (CONFIRMED)

`MemberConfiguration.cs:17`: `builder.Property(x => x.Email).HasMaxLength(500).IsRequired()`. `Member.cs:8`: `public string? Email { get; set; }`. The EF constraint will enforce NOT NULL at the DB level, but C# type allows null — a code path could assign null and silently violate the constraint at SaveChanges.

---

## Section E — ASYCUDA and eReg Sync

### E1. What Is Actually Implemented

**ASYCUDA sync:**
- Oracle read is implemented and functional (pending real connection): `AsycudaSyncService.GetChangedCusDecsAsync` pages through the ASYCUDA change-tracking tables and returns `CusDecSyncRow` DTOs.
- Write path: `CusDecSyncProcessor.ProcessAsync` upserts only the `cus_dec` header table.
- Scheduler: `Worker.cs` with 10-minute interval; watermark stored in `task_schedule_app_details`.

**Tables the sync actually writes:**

| Table | Written | How |
|-------|---------|-----|
| `cus_dec` | Yes | Insert or update (6 fields on update) |
| `task_schedule_app_details` | Yes | Watermark update |

**Tables that are schema-created but never written by any sync:**

| Table | Comment |
|-------|---------|
| `cus_dec_status` | Schema exists; entity exists; no sync writes |
| `cus_dec_inspect_status` | Same |
| `cus_dec_container` | Same |
| `cus_dec_container_status` | Same |
| `cus_dec_item` | Same |
| `cus_dec_tax` | Same |
| `cus_dec_inspection` | Same |
| `cus_dec_inspection_section_tab` | Same |
| `cus_dec_payment_summary` | Same |

The UI pages for status timeline, containers, items, taxes, inspections, and payment summary will return empty data. `docs/dev-sql/cusdec-child-seed.sql` exists as a manual seed for development but is not part of any automated sync.

### E2. Scheduling and Idempotency

- **Interval:** 10 minutes (fixed delay, not drift-corrected).
- **Watermark:** `LastRunDateTime` in `task_schedule_app_details`. Advances only on success. First run falls back to `now() − 26h`.
- **Idempotency:** Unique index on `cus_dec_external_system_number` prevents duplicate inserts. The processor's dictionary lookup prevents EF from double-tracking the same row. Re-running the same window re-applies the 6 mutable update fields (safe).

### E3. Failure Handling

- Per-row Oracle mapping errors: caught, logged, row skipped. `AsycudaSyncService.cs:97-100`.
- Full sync failure: watermark not advanced. Next run retries from the last successful watermark.
- `OperationCanceledException` during delay: loop exits cleanly (not recorded as failure).
- `OperationCanceledException` during sync: not recorded as failure (service shutdown).

### E4. What Is Still Fake or Stubbed

| Component | State | File:line |
|-----------|-------|-----------|
| `IEregService` (production) | `EregService` when `Ereg:ApiUrl` and `Ereg:Secret` are set, otherwise `ClosedEregService` (unavailable). | `EregSetup.cs` |
| `MasterActivationService.SetupDefaultSubscription` | Explicit stub — logs warning, does nothing. | `MasterActivationService.cs:123-133` |
| All child-table syncs (status, items, containers, taxes, inspections, payments) | No code exists for any of these. | — |
| `OfficeCode` table population | No sync or seed populates this. Referenced by FK on `CusDecReadyToProcessSetting`. | — |

---

## Findings

### SVC-1 — High — `LoadExitedIdsAsync` compares raw ASYCUDA codes against CDNS labels — SUSPECTED

**File:** `CusDecService.cs:730-757`

```csharp
private static readonly string[] ExitRawStatuses =
    [DashboardCalculator.ExitedStatus, DashboardCalculator.CancelledStatus];
// ...
.Where(s => s.Status != null && ExitRawStatuses.Contains(s.Status))
```

`s.Status` is a raw ASYCUDA status code from `cus_dec_statuses.status`. `DashboardCalculator.ExitedStatus = "Totally exited"` and `CancelledStatus = "Cancelled"` are the CDNS-mapped labels (they are used as resolved labels in `DashboardCalculator.IsExited()` / `IsCancelled()` where `CurrentStatus()` returns a resolved CDNS label). The comment at line 730 calls them "Raw ASYCUDA status strings", but these are CDNS label constants.

If the production `cus_dec_status_mappings` table does NOT contain identity mappings for these two strings (i.e., the actual ASYCUDA raw codes differ from "Totally exited" / "Cancelled"), the `IsExited` and `IsExited: true` badges on the CusDec workspace list page will never fire. SUSPECTED — requires production mapping data to confirm. What would prove it: query `SELECT asycuda_status FROM cus_dec_status_mappings WHERE cdns_status IN ('Totally exited', 'Cancelled')`.

---

### SVC-2 — High — Dashboard loads entire status history for all visible CusDecs per request — CONFIRMED

**File:** `DashboardSupport.cs:51-70`

Inline `db.CusDecStatuses.Where(s => s.CusDecId == c.CusDecId).ToList()` within a `.Select()` over all visible CusDecs. No Take, no limit on either CusDecs or their statuses. For a company with thousands of declarations, every dashboard request materialises the full status history of every declaration into memory. A single declaration can have 34,000+ status rows (noted at `CusDecService.cs:684`). No `AsNoTracking()`. This will cause severe performance degradation at production volumes.

---

### SVC-3 — High — `SetupDefaultSubscription` is an explicit stub — CONFIRMED

**File:** `MasterActivationService.cs:123-133`

```csharp
private async Task SetupDefaultSubscription(long memberId, int companyId, CancellationToken ct)
{
    // Stub: MemberSubscription requires a SubscriptionId FK...
    _logger.LogWarning(
        "SetupDefaultSubscription not yet implemented — member {MemberId} ...");
    await Task.CompletedTask;
}
```

After a master activates their account, no subscription is created. The master must manually create a subscription request from the dashboard. CONFIRMED.

---

### SVC-4 — High — Email delivery is a stub; all OTPs are only logged — CONFIRMED — RESOLVED 11 Dec 2026

**File:** `LoggingEmailService.cs:14-18`

`IEmailService.SendOtpAsync` logs the OTP via `ILogger.LogInformation`. No SMTP or email API is wired. Password-reset, signup OTPs, and future notification emails are silently dropped in all environments. CONFIRMED.

**Resolved 11 Dec 2026:** `MailService` sends signup and password-reset codes over SMTP (`Smtp:*` settings).

---

### SVC-5 — High — All CusDec child tables are empty; only the header is synced — CONFIRMED

No sync code writes to `cus_dec_status`, `cus_dec_inspect_status`, `cus_dec_container`, `cus_dec_container_status`, `cus_dec_item`, `cus_dec_tax`, `cus_dec_inspection`, `cus_dec_inspection_section_tab`, or `cus_dec_payment_summary`. The UI pages for status timeline, container tracking, items, taxes, inspections, and payment summary will return empty data in production. CONFIRMED by reading all service files.

---

### SVC-6 — High — `ClosedEregService` permanently blocks production master login — CONFIRMED — RESOLVED 24 Dec 2026

**File:** `FakeEregService.cs:23-36`

In non-Development environments without `Ereg:UseFake=true`, `ClosedEregService` is used. It always returns `false` and logs `LogError`. Any master with `RequiredEregVerification = true` (pre-activated masters) cannot log in because their credentials can never pass eReg validation. No real eReg HTTP client exists. CONFIRMED.

**Resolved 24 Dec 2026:** `Ereg:UseFake` and the hard-coded password were removed. Development runs `FakeEregService`; elsewhere the real `EregService` runs when `Ereg:ApiUrl` (https) and `Ereg:Secret` are set and are not placeholders, otherwise `ClosedEregService`, which answers "unavailable" (no login attempt used) with a startup warning. The rule is in `EregSetup.cs`.

---

### SVC-7 — Medium — `MemberSubscription.CompanyMasterMemberId` has no index — CONFIRMED

**File:** `MemberSubscriptionConfiguration.cs` (no index defined); used at `MasterSubscriptionService.cs:46`, `MasterSubscriptionRequestService.cs:46`

`WHERE s.CompanyMasterMemberId == masterId` has no supporting index. Subscription list and detail queries for the master portal will sequential-scan `member_subscriptions`. CONFIRMED.

---

### SVC-8 — Medium — `SubscriptionAccessService.CheckAsync` loads tracked entity unnecessarily — CONFIRMED

**File:** `SubscriptionAccessService.cs:38-41`

Gate is read-only; no SaveChanges follows. Missing `.AsNoTracking()` causes EF to track the subscription and company unnecessarily on every gated request. CONFIRMED.

---

### SVC-9 — Medium — Clock abstraction bypassed with `DateTime.UtcNow` / `DateTimeOffset.UtcNow` — CONFIRMED

| File:line | Value |
|-----------|-------|
| `MemberSubscriptionRequestService.cs:158` | `DateTimeOffset.UtcNow` for `RequestedDateTime` |
| `MasterActivationService.cs:137` | `DateTime.UtcNow` for claim datetimes (service has no `IBusinessClock` injection) |
| `SignupService.cs:155` | `DateTime.UtcNow` for `TemporaryMember.CreatedDateTime` |
| `SignupService.cs:251` | `DateTimeOffset.UtcNow` for `MemberUser.CreatedDateTime` |

`MasterSubscriptionRequestService` and other master-side services correctly use `_clock.Now()`. Inconsistent. Makes these paths non-deterministic in tests. CONFIRMED.

---

### SVC-10 — Medium — `NotificationService` pagination is unstable — CONFIRMED

**File:** `NotificationService.cs:38-39`

Sort key `NotificationDateTime DESC, IsSeen ASC` has no ID tiebreaker. When two notifications share the same timestamp and seen-state, page boundaries are non-deterministic. CONFIRMED.

---

### SVC-11 — Medium — `CusDecStatusMapping` has no unique index on `(AsycudaStatus, OfficeCode)` — CONFIRMED

**File:** `CusDecStatusMappingConfiguration.cs`

Duplicate `(AsycudaStatus, OfficeCode)` pairs allowed. `AsycudaStatusResolver` uses last-write-wins if duplicates exist. `ContainerStatusMapping` has the equivalent unique constraint (via computed keys). CONFIRMED.

---

### SVC-12 — Medium — `Member.Email` is EF-required but C# nullable — CONFIRMED

**File:** `MemberConfiguration.cs:17`, `Member.cs:8`

EF config: `.IsRequired()`. Entity: `string? Email`. A null assignment in C# would only fail at SaveChanges, not at compile time. The only writer (`SignupService.SetPasswordAsync:235`) assigns `tempMember.Email` which is itself nullable. CONFIRMED.

---

### SVC-13 — Low — `MemberLoginSession.Key` is never assigned — CONFIRMED

**File:** `MemberLoginSession.cs:14`, `MemberLoginSessionIssuer.cs`

Column exists in schema; always null. CONFIRMED.

---

### SVC-14 — Low — `TemporaryMember.Password` / `.PasswordSalt` are never assigned — CONFIRMED

**File:** `TemporaryMember.cs:21-22`, `SignupService.cs`

Fields exist in entity; never written. CONFIRMED.

---

### SVC-15 — Low — `MemberNotification.CusDecId` FK is configured but never assigned — CONFIRMED

**File:** `MemberNotificationConfiguration.cs:34-38`

Restrict FK to `CusDec.CusDecId`. All notification creation code leaves `CusDecId` as null. CONFIRMED.

---

### SVC-16 — Low — `SubscriptionRequest.Company` FK uses `SetNull` inconsistently — CONFIRMED

**File:** `SubscriptionRequestConfiguration.cs:50`

All other Company FKs use Restrict or Cascade. `SetNull` on Company delete would silently orphan subscription requests. No hard-delete endpoint exists; benign now but inconsistent. CONFIRMED.

---

### SVC-17 — Low — 24 AdminPortal and infrastructure tables have no service reader or writer — CONFIRMED

Listed in Section D2. All are in the DbContext, all have EF configurations; none are accessed by any application service. These include the entire AdminPortal access-control hierarchy (User, Employee, Group, Module, Menu, etc.), `SystemSerial`, `SystemActivityLog`, `SystemErrorLog`, `SmtpMailSetting`, `CustomerSupportTicket`, `CusDecReadyToProcessSetting`, `ReadyToProcessConsignee`, `OfficeCode`, `CompanyStatusDetail`, `CusDecInspectionMapping`, `CusDecInspectionSectionTabStatusMapping`. CONFIRMED.

**Corrected 24 Dec 2026:** `MemberActivityLog` was in this list and in the 24 of the title. It is in use: see Section D2.

---

## Coverage Table

| File | Lines | Read | Reason if not full |
|------|-------|------|--------------------|
| `Services/Auth/LoginService.cs` | 126 | Full | |
| `Services/Auth/MasterActivationService.cs` | 161 | Full | |
| `Services/Auth/PasswordResetService.cs` | 102 | Full | |
| `Services/Auth/MemberLoginSessionIssuer.cs` | 81 | Full | |
| `Services/Auth/AuthCacheKeys.cs` | 7 | Full | |
| `Services/SignupService.cs` | 268 | Full | |
| `Services/Subscriptions/SubscriptionAccessService.cs` | 109 | Full | |
| `Services/Subscriptions/MemberSubscriptionKeyService.cs` | 159 | Full | |
| `Services/Subscriptions/MemberSubscriptionService.cs` | 48 | Full | |
| `Services/Subscriptions/MemberSubscriptionRequestService.cs` | 223 | Full | |
| `Services/Subscriptions/MasterSubscriptionRequestService.cs` | 453 | Full | |
| `Services/Subscriptions/MasterSubscriptionService.cs` | 232 | Full | |
| `Services/Cusdec/CusDecSubscriptionScope.cs` | 113 | Full | |
| `Services/Cusdec/CusDecService.cs` | 951 | Full | |
| `Services/Cusdec/ContainerService.cs` | 325 | Full | |
| `Services/Cusdec/ContainerStatusResolver.cs` | 81 | Full | |
| `Services/AsycudaStatusResolver.cs` | 92 | Full | |
| `Services/ColomboBusinessClock.cs` | 26 | Full | |
| `Services/Dashboard/MemberDashboardService.cs` | 99 | Full | |
| `Services/Dashboard/CompanyDashboardService.cs` | 119 | Full | |
| `Services/Dashboard/DashboardSupport.cs` | 88 | Full | |
| `Services/Notifications/NotificationService.cs` | 79 | Full | |
| `Services/Profile/ProfileService.cs` | 240 | Full | |
| `Services/Profile/FileSystemProfileImageStorage.cs` | 74 | Full | |
| `Services/Profile/ImageSniffer.cs` | 39 | Full | |
| `Services/Support/SupportContentCache.cs` | 38 | Full | |
| `Services/Support/SupportService.cs` | 19 | Full | |
| `ExternalServices/AsycudaSyncService.cs` | 200 | Full | |
| `ExternalServices/FakeEregService.cs` | 36 | Full | |
| `Sync/CusDecSyncProcessor.cs` | 116 | Full | |
| `Cdns.Worker/Worker.cs` | 97 | Full | |
| `Cdns.Worker/Program.cs` | 9 | Full | |
| `Notifications/LoggingEmailService.cs` | 18 | Full | |
| `Security/Pbkdf2PasswordHasher.cs` | 26 | Full | |
| `Persistence/UtcDateTimeOffsetInterceptor.cs` | 44 | Full | |
| `Persistence/UtcDateTimeOffsetCommandInterceptor.cs` | 77 | Full | |
| `Persistence/CdnsDbContext.cs` | 88 | Full | |
| `Persistence/DependencyInjection.cs` | 88 | Full | |
| `Application/Feature/Dashboard/DashboardCalculator.cs` | 170 | Full | |
| `Application/Feature/Dashboard/DashboardModels.cs` | 69 | Full | |
| `Application/Feature/Subscriptions/SubscriptionUsability.cs` | 82 | Full | |
| `Application/Feature/Subscriptions/SubscriptionExpiry.cs` | 46 | Full | |
| `Application/Feature/Subscriptions/SubscriptionDurationFormat.cs` | 41 | Full | |
| `Application/Feature/Cusdec/CusDecDtos.cs` | 216 | Full | |
| `Application/Interfaces/IBusinessClock.cs` | 23 | Full | |
| `Application/Interfaces/SriLankaTime.cs` | 43 | Full | |
| `Application/DTOs/Sync/CusDecSyncRow.cs` | 27 | Full | |
| `Application/Notifications/NotificationEmailResolver.cs` | 21 | Full | |
| All 48 Domain entity files | 987 total | Full | |
| All 48 EF configuration files | 1,722 total | Full | |
| `Persistence/Seed/AuthSeedData.cs` | 537 | Not read | Audit rules: seed data files excluded |
| `Persistence/Seed/MemberPortalSeedData.cs` | 537 | Not read | Audit rules: seed data files excluded |
| All Migrations files (4 + snapshot) | — | Not read | Audit rules: migrations excluded |
| Application interface files (ILoginService, etc.) | ~200 total | Not read | Thin contract files; implementations fully read |

*End of 02-services-data.md. Part 3 of the audit is complete.*
