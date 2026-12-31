# Master "Members & Subscriptions" — trace and plan

Date: 2026-12-16 · Branch: `feature/QA` · Scope: read-only trace of source code, then a plan. Nothing was built, run, migrated, seeded, committed or staged. No database connection was made and no `.env` or `appsettings.Development.json` was opened.

Labels used: **CONFIRMED** (file:line read in source), **INFERRED** (conclusion from source, reason given), **NOT FOUND** (search performed; what was searched is stated), **NOT CHECKED** (could not be verified from source or outside scope).

Paths are relative to the repo root. `BE` = `backend/src/`, `FE` = `frontend/src/`.

---

## Summary

- **Why `member_activity_logs` is empty:** nothing in the code writes to it. The table, entity, EF configuration and index exist, but there is no writer, no interceptor, no `SaveChanges` override and no middleware that inserts into it. It is not a broken writer; the feature was never implemented. The same conclusion appears in `docs/audit/02-services-data.md:773` and `docs/parity/rewrite-asycuda-and-logic-inventory.md:139`.
- **What does get written today** for a Member: successful logins (`member_login_sessions`, `member_user_login_details`), password, email and reset changes (`member_users`, `members`, `member_login_sessions`), and subscription requests, approvals, rejections and deactivations (`subscription_requests`, `member_subscriptions`, `member_subscription_status_histories`, `member_notifications`), plus CusDec claim, disclaim, complete and reopen (columns on `cusdecs`).
- **Failed logins, lockouts and logouts are not recorded** in any table with history. Failed-attempt counts live in `IMemoryCache`.
- **Plan:** one small `IMemberActivityLogger` writes to the existing `member_activity_logs` table through its own DbContext scope, after the action commits, inside try/catch. Read endpoints are Master-only and scoped by company id. The Members page replaces the ComingSoon route. Most of the data needed for the Members list already exists. Activity needs the logger.
- **Decisions** are in section G. Nothing in this report needs a migration to start; schema and index changes are described in F and need your explicit request.

---

## Findings (severity per `docs/audit/RULES.md` item 10)

| # | Sev | Finding | Status |
|---|---|---|---|
| F1 | High | `member_activity_logs` has no writer anywhere. | CONFIRMED |
| F2 | High | Failed Member logins leave no history. Below the 5th failure only `IMemoryCache` changes; the 5th failure sets a flag on `member_users`. | CONFIRMED |
| F3 | High | The IP-based failed-login limiter covers only the admin login path. The Member login (`/api/auth/login`) has no IP limiter. | CONFIRMED |
| F4 | High | Subscription list scopes by approving Master (`CompanyMasterMemberId`); dashboard scopes by company mapping. The same Master can see different counts and lists. | CONFIRMED |
| F5 | Medium | `LastLoginAttemptDateTime` is overwritten on every successful login, so it cannot serve as "last failed attempt". | CONFIRMED |
| F6 | Medium | `member_user_login_details` has an index on `member_id` only. No index supports "latest login per member" or "logins for one member, newest first" with `login_date_time`. | CONFIRMED |
| F7 | Medium | `member_subscriptions` has no index on `company_master_member_id`, which the current Master list filters on. | CONFIRMED |
| F8 | Medium | Soft-deleted members are hidden by a global query filter, so their subscriptions silently drop out of Master lists. | CONFIRMED |
| F9 | Medium | No code creates a `CompanyMemberMapping` for a regular Member. Only the admin portal (any member) and seeds create them. | CONFIRMED |
| F10 | Medium | Master pages format dates in browser-local time, not Asia/Colombo. Member pages use `lib/colomboTime.js`. | CONFIRMED |
| F11 | Medium | `SetupDefaultSubscription` is a stub. A newly activated Master gets no subscription row. | CONFIRMED |
| F12 | Medium | Activation's bulk claim uses `ExecuteUpdateAsync`, which skips `SaveChanges`. Any logger hooked into `SaveChanges` would miss these claims. | CONFIRMED |
| F13 | Medium | Expired `member_login_sessions` rows are never cleaned up (only logout, password change and reset delete them). | CONFIRMED (absence: NOT FOUND in `BE/Cdns.Worker`, `BE/Cdns.Infrastructure/Sync`, and any service) |
| F14 | Medium | Member-side persistence code uses Postgres-only constructs (`citext`, `now()`, `EF.Functions.ILike`). This matters for the SQL Server move. | CONFIRMED |
| F15 | Low | Failed-login response differs by path: the 5th failure returns `InvalidCredentials` (password branch) but `AccountLocked` (eReg branch). | CONFIRMED |
| F16 | Low | Login history is best-effort: a failed `member_user_login_details` insert is logged as a warning and the login continues, so gaps are possible. | CONFIRMED |
| F17 | Low | Disclaim has no reason field: `DisclaimAsync` takes only `(memberSubscriptionId, cusDecId)`. | CONFIRMED |
| F18 | Low | `LoginUserActivity` (admin) has a DbSet and configuration but no writer. | CONFIRMED (NOT FOUND for writers) |
| F19 | Low | Admin actions on members (activate, suspend, reset password) go to `system_activity_logs`, not to member activity. | CONFIRMED |
| F20 | Low | IP accuracy depends on trusted-proxy config outside Development. | NOT CHECKED (configuration values are in `appsettings` files, not opened) |

Critical: none found. Authorization on existing Master endpoints is company-independent but record-scoped (see Part 2). The member photo endpoint is self-only.

---

## PART 1 — Why `member_activity_logs` is empty

### 1.1 Entity, configuration, nullability, indexes, references

**Entity** — `BE/Cdns.Domain/Entities/MemberLoginTables/MemberActivityLog.cs:5-16`
- `MemberActivityLogId` long · `Activity` string? · `ActivityJson` string? · `StoredProcedureName` string? · `LogDateTime` DateTimeOffset? · `MemberId` long? · `Member` Member?
- Comment at :14: "NULL means 'no member'. Legacy stored 0…"

**Configuration** — `BE/Cdns.Infrastructure/Persistence/Configurations/MemberLogin/MemberActivityLogConfiguration.cs:9-28`
- Key `MemberActivityLogId`, identity by default (:11-12).
- `Activity` max 200 (:14). `StoredProcedureName` max 300 (:15). `ActivityJson` unbounded text (:16).
- `LogDateTime` nullable, **no default** and no `IsRequired` (:18-20; comment says it stays nullable "until the NullLog check").
- FK `MemberId` nullable, `OnDelete(Restrict)` (:23-27).
- No query filter (the login tables have one; this one does not).
- No index in configuration.

**Migration DDL** — `BE/Cdns.Infrastructure/Migrations/20261122133116_InitialSchema.cs:464-484`
- Table `member_activity_logs`; `log_date_time` is `timestamptz` nullable (:472); `member_id` nullable bigint (:473).
- Index: `ix_member_activity_logs_member_id` only (:1386-1388). No index on `log_date_time` or `activity`.

**Writers / references (whole repo, excluding obj/bin)** — `grep MemberActivityLog|member_activity_logs|ActivityLog`:
- `BE/Cdns.Infrastructure/Persistence/CdnsDbContext.cs:39` — `DbSet<MemberActivityLog> MemberActivityLogs`. This is the only code reference outside the entity, its configuration and migrations.
- `docs/` mentions only (`docs/audit/02-services-data.md:736,773,1033`, `docs/fk-audit-report.md:79`).
- **NOT FOUND:** any `.Add(`, `AddRange`, raw SQL, stored-procedure call, or test that writes or reads it. Tests reference `MemberUserLoginDetail` and `MemberLoginSession` only.

### 1.2 Is anything meant to write it?

- **SaveChanges override:** NOT FOUND. `CdnsDbContext.cs` has only `OnModelCreating` (:83) as an override.
- **Interceptors:** registered at `BE/Cdns.Infrastructure/DependencyInjection.cs:47-54` — `UtcDateTimeOffsetInterceptor` (converts `DateTimeOffset` values to UTC in `SavingChanges`, `BE/Cdns.Infrastructure/Persistence/UtcDateTimeOffsetInterceptor.cs:13-27`) and `UtcDateTimeOffsetCommandInterceptor`. Neither writes activity.
- **Middleware:** `BE/Cdns.Api/Program.cs:164` registers only `FailedLoginRateLimitMiddleware`, which does not write to the database.
- **Service:** NOT FOUND. No `IMemberActivity*`, `IActivityLogger` or similar exists in `BE/Cdns.Application` or `BE/Cdns.Infrastructure`.
- **Conclusion (CONFIRMED):** the table is registered with EF and never written. Nothing else is missing.

### 1.3 Trace: Member login, endpoint to database

Endpoint: `POST /api/auth/login` — `BE/Cdns.Api/Endpoints/Auth/AuthEndpoints.cs:16-34`, with `TurnstileEndpointFilter` (`AddEndpointFilter`, :31). `TurnstileEndpointFilter.cs` and `TurnstileCheck.cs` contain no `Db`, `SaveChanges` or `Log` references (grep), so they write nothing (CONFIRMED by grep; the file bodies were not read in full).

Service: `ILoginService.LoginAsync` → `BE/Cdns.Infrastructure/Services/Auth/LoginService.cs:43-140`.

Step by step, with the database writes:

| Step | Location | DB effect |
|---|---|---|
| Load user + member | LoginService:45-47 | SELECT `member_users` JOIN `members` |
| Unknown user | :49-50 | none |
| Locked, window still open | :54-66 | none (returns `AccountLocked`) |
| Locked, window expired | :59-60 | UPDATE `member_users.is_wrong_attempt` = false (SaveChanges) |
| Master needing eReg activation | :70-101 | cache only; on 5th failure UPDATE `member_users` (:86-88) |
| Inactive account | :108-109 | none |
| Wrong password | :111-130 | cache counter only (`IMemoryCache`, :113-120); on 5th failure UPDATE `member_users.is_wrong_attempt` + `last_login_attempt_date_time` (:122-127) |
| **Success** | :132-135 | **UPDATE `member_users`**: `is_wrong_attempt=false`, `last_login_attempt_date_time=now` (SaveChanges :135) |
| Issue session | :137 → `MemberLoginSessionIssuer.IssueAsync` | see below |

`MemberLoginSessionIssuer.IssueAsync` — `BE/Cdns.Infrastructure/Services/Auth/MemberLoginSessionIssuer.cs:32-80`:
1. **INSERT `member_login_sessions`** (`SessionId` = new GUID, `LoginDateTime` = UTC) — :34-42, SaveChanges :42.
2. Cookie `session_id`, HttpOnly, 8 h (:49-55; 8 h hard-coded also at `SessionCookieAuthHandler.cs:41`).
3. **INSERT `member_user_login_details`** (IP from `RemoteIpAddress` :62, UA from header :63, both truncated) — :65-72, SaveChanges :72. Best-effort: failure is logged as a warning and login continues (:74-77).

**Tables written by a successful Member login: 3**
1. `member_users` (UPDATE, every success)
2. `member_login_sessions` (INSERT)
3. `member_user_login_details` (INSERT, best-effort)

Plus `member_users` UPDATEs in the lock/unlock branches above. Three separate `SaveChanges` calls, no transaction across them.

**`member_activity_logs` is not written.**

### 1.4 Other actions: where they write

Route and service citations are file:line. "Written to activity log" is NOT FOUND for every row, so the column is omitted.

| Action | Route / entry | Recorded elsewhere (DB writes today) | Not recorded |
|---|---|---|---|
| Login success | `AuthEndpoints.cs:16`; `LoginService.cs:132-135`; `MemberLoginSessionIssuer.cs:34-72` | `member_users` (UPDATE), `member_login_sessions` (INSERT), `member_user_login_details` (INSERT) | Nothing else. Activity row missing. |
| Logout | `AuthEndpoints.cs:64-80` | `member_login_sessions` DELETE (:74-75); cookie cleared (:79) | Logout time is lost (row deleted). |
| Failed login (wrong password, below 5) | `LoginService.cs:111-120` | none (cache counter only) | Entire event. |
| Failed login (5th, locks account) | `LoginService.cs:122-127` | `member_users` UPDATE `is_wrong_attempt`, `last_login_attempt_date_time` | Count of failures, IP, UA. |
| Failed login (unknown user / inactive) | `LoginService.cs:49-50`, `108-109` | none | Entire event. |
| Lockout (blocked attempt while locked) | `LoginService.cs:54-66` | none | Every blocked attempt. |
| Lockout auto-expire | `LoginService.cs:59-60` | `member_users` UPDATE | Unlock event. |
| Password change | `MemberProfileController.cs:28-29` → `ProfileService.ChangePasswordAsync` (`ProfileService.cs:84-157`) | `member_users` UPDATE password/salt/`is_wrong_attempt` (:137-139); `member_login_sessions` DELETE of other sessions (:147-153); SaveChanges :155 | Who/when/IP; failed current-password attempts (only the cache counter). |
| Password reset: request code | `AuthEndpoints.cs:128`; `PasswordResetService.cs:37-73` | `member_users` UPDATE `activation_code`, `is_active_otp`, `last_otp_generated_date_time` (:54-57); email sent (:61-63) | Request event as history (only the last timestamp is kept). |
| Password reset: verify OTP | `AuthEndpoints.cs:138`; `PasswordResetService.cs:79-95` | `member_users` UPDATE `is_wrong_attempt=false` (:91-92) | Verification event. |
| Password reset: complete | `AuthEndpoints.cs:152`; `PasswordResetService.cs:97-130` | `member_login_sessions` DELETE all for member (:113-116); `member_users` UPDATE password, OTP, lock (:118-124); SaveChanges :125 | Reset event; sessions removed with no record. |
| Notification email change | `MemberProfileController.cs:47`; `ProfileService.cs:159-191` | `members.notification_email` UPDATE (:187-188) | **Old value and time.** Overwritten. |
| Subscription request | `MemberController.cs:70`; `MemberSubscriptionRequestService.cs:121-193` | `subscription_requests` INSERT (:162-163) + request number UPDATE (:166-167); `member_notifications` INSERT per mapped company member (:170-190) | Requester IP/UA. |
| Subscription request cancel | `MemberController.cs:89`; `MemberSubscriptionRequestService.cs:196-212` | `subscription_requests` UPDATE status = Cancelled (:209-210) | Cancel event as history (status only). |
| Approve | `MasterController.cs:107`; `MasterSubscriptionRequestService.cs:208-303` (transaction) | `member_subscriptions` INSERT (:272-273) + number/key UPDATE; `subscription_requests` status UPDATE; `member_notifications` INSERT (:289); COMMIT (:302) | Approver is stored (`ResponderId`) but no event row. |
| Reject | `MasterController.cs:80`; `MasterSubscriptionRequestService.cs:113-151` | `subscription_requests` UPDATE status, comment, responder (:139-148 area); `member_notifications` INSERT (:137); SaveChanges :149 | Event row. |
| Deactivate | `MasterController.cs:153`; `MasterSubscriptionService.cs:180-208` | `member_subscriptions` status UPDATE; `member_subscription_status_histories` INSERT (:196-203, with `MasterMemberId` and `Comment`); SaveChanges :205 | Nothing missing: this table already is an activity history. |
| Claim (activation bulk claim) | `MasterActivationService.cs:129`, `167-192` | `cusdecs` claim columns via `ExecuteUpdateAsync` (:175-187), **no SaveChanges** | Per-CusDec activity; skips interceptors. |
| Claim / acknowledge (member action, legacy "claim") | `CusDecController.cs:74-77`; `CusDecService.cs:224-251` | `cusdecs.{declarant|consignee}_claimed_by_id` + `_claimed_date_time` (:245-247) | Activity row. |
| Disclaim | `CusDecController.cs:79-82`; `CusDecService.cs:255-286` | `cusdecs` disclaimed columns (:279-281) | Activity row; **no reason field** (F17). |
| Complete | `CusDecController.cs:84-87`; `CusDecService.cs:289-326` | `cusdecs` completed columns (:319-321) | Activity row. |
| Reopen | `CusDecController.cs:89-92`; `CusDecService.cs:329-356` | `cusdecs` completed columns cleared (:349-351) | Activity row; previous completion values lost. |

Admin-side actions that touch member accounts write `system_activity_logs` (not member activity): `SaveWithAuditAsync` at `BE/Cdns.Api/Controllers/AdminPortalController.cs:3400-3412`, called for "Activated member account" (:2429), "Reset member password" (:2537), "Changed member subscription type" (:2577) and "Created company-member mapping" (:2620). Those rows carry `EmployeeId`, not `MemberId` (F19).

---

## PART 2 — What already exists

### 2.1 Sidebar, route, ComingSoon

- Sidebar: `FE/components/portal/PortalLayout.jsx:42` — `{ to: '/company/members', label: 'Members', Icon: Users, subtitle: 'Members and subscriptions.' }`. Next entries: `:43` Requests, `:44` Subscriptions, `:45` Payments.
- Route: `FE/App.jsx:236` — `<Route path="members" element={<ComingSoon title="Members & Subscriptions" />} />`, inside `<Route path="/company" element={<PortalGuard portal="Company" />}>` (:229).
- ComingSoon: `FE/pages/portal/ComingSoon.jsx` (full read) — uses `Card`, `EmptyState`, `PageTransition` from `components/ui`.
- Related Master pages (for pattern): `FE/pages/company/subscriptions/MasterSubscriptionsPage.jsx` (filters, `DataTable`, paging, :63 `apiGet('/api/master/subscriptions?...')`) and `MasterSubscriptionDetailPage.jsx` (:56 `apiGet('/api/master/subscriptions/${id}')`, :68 deactivate via `apiPost`). Routes at `App.jsx:240-241`. Styles `master-subscriptions.css`, `master-subscription-detail.css`.

### 2.2 Reusable components

From `FE/components/ui/index.js` (full read): `Button`, `Card`, `StatTile`, `Pill`, `DataTable`, `PageHeader`, `EmptyState`, `PageTransition`, `DotPagination`, `Modal`, `ToastProvider`/`useToast`.
- `DataTable` (`components/ui/DataTable.jsx:6-40`): `columns` `[{key, header, render?, align?, width?}]`, `rows`, `rowKey`, `empty`. Presentational only; no paging.
- `DotPagination` (`components/ui/DotPagination.jsx:16`): `page`, `totalCount`, `pageSize`, `onPageChange`.
- `Pill` (`Pill.jsx:3`): `tone` (`green`, `red`, `amber`, `grey`).
- Portal chrome: `FE/components/portal/portalChrome.js` (`usePortalChrome`, used by MasterSubscriptionsPage).
- API client: `FE/lib/api.js` (`apiGet`, `apiPost`).
- Colombo formatting helpers: `FE/lib/colomboTime.js` (`colomboDateTime` :41, `relativeTime` :26, timezone `Asia/Colombo` :10, :45). Used by Member notifications (`pages/member/notifications/NotificationsPage.jsx:9`).

### 2.3 Master subscription endpoints and ownership guard

- Controller: `BE/Cdns.Api/Controllers/MasterController.cs:8-9` — `[Route("api/master")]`, `[Authorize(Policy = "MasterOnly")]`.
- Policy: `BE/Cdns.Api/Program.cs:78` — `RequireClaim("MemberType", "CompanyMasterMember")`. Claim-level only.
- Subscription endpoints: `GET /api/master/subscriptions` (:130-143), `GET /api/master/subscriptions/{id}` (:145-151, returns 404 when service returns null), `POST /api/master/subscriptions/{id}/deactivate` (:153-171).
- **Ownership guard (record level):** `MasterSubscriptionService.cs:47` (list: `where s.CompanyMasterMemberId == masterId`) and `:137` (detail, same condition). So the guard is "I approved this subscription", not "my company's subscription". Deactivate uses the same filter (`:186-188`).
- Paging: `GetSubscriptionsAsync` (`MasterSubscriptionService.cs:29-41`) clamps `pageSize` to 1-100 and `page` ≥ 1.
- Request endpoints: `MasterController.cs:26-108` (list, pending, get, reject, plans, approve). Request ownership: `MasterCompanyIdsAsync` (`MasterSubscriptionRequestService.cs:435-440`) returns the Master's mapped company ids; requests are filtered by `companyIds.Contains(r.CompanyId)` (:125 reject, :222 approve).
- Not found: a Master endpoint listing members (no `/api/master/members` exists; `MasterController` has only the 11 routes above).

### 2.4 Login history entity

- `BE/Cdns.Domain/Entities/MemberLoginTables/MemberUserLoginDetail.cs:5-15` — `MemberUserLoginDetailId`, `MemberId`, `Member`, `LoginDateTime`, `IpAddress`, `UserAgent`.
- Config: `BE/Cdns.Infrastructure/Persistence/Configurations/MemberLogin/MemberUserLoginDetailConfiguration.cs:9-30` — `LoginDateTime` required, `HasDefaultValueSql("now()")` (:17, Postgres-only, F14); IP max 50 (:19); UA unbounded (:20); FK restrict (:23-26); **query filter `!x.Member.IsDeleted`** (:29).
- Index: `ix_member_user_login_details_member_id` only (`InitialSchema.cs:1447-1449`). **No composite index on `(member_id, login_date_time)`** (F6).
- Written only on successful login (F: `MemberLoginSessionIssuer.cs:65`, reached only from `LoginService.cs:137` and `MasterActivationService.cs:151`).
- Session table: `MemberLoginSession.cs:5-16`, config `MemberLoginSessionConfiguration.cs:11-34` (unique `session_id` :15, citext `user_name` :19, `now()` :25, query filter :34).
- Existing admin read path to copy: `BE/Cdns.Api/Controllers/AdminPortalController.cs:1375-1440` — `member-login-details/search`, page size only 10/25/50, `IgnoreQueryFilters()` join with `DefaultIfEmpty`, `OrderByDescending(loginDateTime).ThenByDescending(id)`. Note it uses `EF.Functions.ILike` (Postgres, F14).

### 2.5 How a Member connects to a company

- **Connection by request:** `MemberSubscriptionRequestService.CreateRequestAsync` (`:121-166`) stores `SubscriptionRequest.CompanyId` for the requesting member. Company is chosen by TIN lookup (`LookupCompanyByTinAsync`, `:108-119`) in the UI; the stored key is `CompanyId`, not TIN.
- **Connection by subscription:** approval writes `MemberSubscription.CompanyId` (from the request, `MasterSubscriptionRequestService.cs:252`) and `CompanyMasterMemberId` (approving Master, `:253`). `Company` has `CompanyId`, `TinNumber`, `CompanyStatusEnum` (`Company.cs:3-16`).
- **Company mapping:** `CompanyMemberMapping` (`CompanyMemberMapping.cs:5-20`, unique `(CompanyId, MemberId)` at `CompanyMemberMappingConfiguration.cs:34`, soft delete `IsDeleted`).
  - Writers: seeds (`Seed/AuthSeedData.cs:24,54` — Masters); admin portal `CreateCompanyMemberMapping` (`AdminPortalController.cs:2603-2620`, any existing member, **no `MemberType` check**, audited to `system_activity_logs`).
  - **NOT FOUND:** any automatic writer for regular Members. `SignupService.cs:140-149` reads mappings to check a Master's email; it does not write.
  - Master's companies come only from mappings (`MasterCompanyIdsAsync`, `MasterSubscriptionRequestService.cs:435-440`).
- **Verified earlier finding "regular Members get no company mapping row":** CONFIRMED for code. Whether any exist in the database: NOT CHECKED (no DB access, per rules).

### 2.6 Verification of the earlier findings

| Earlier finding | Result | Evidence |
|---|---|---|
| Regular Members get no company mapping row | CONFIRMED (code); data NOT CHECKED | F9; no automatic writer |
| Subscription list scopes by approving Master; dashboard by company | CONFIRMED | List `MasterSubscriptionService.cs:47`, detail `:137`; dashboard `CompanyDashboardService.cs:41-55` (mapping → company ids → `MemberSubscriptions.Where(s => companyIds.Contains(s.CompanyId))`) |
| No index for latest login per member | CONFIRMED | only `ix_member_user_login_details_member_id` (`InitialSchema.cs:1447-1449`) |
| Only successful logins are saved | CONFIRMED | `MemberLoginSessionIssuer.cs:65` reached only from successful paths (`LoginService.cs:137`, `MasterActivationService.cs:151`) |
| Photo endpoint is self-only | CONFIRMED | `MemberProfileController.cs:84-94` → `ProfileService.cs:228-237` uses `_currentUser.MemberId`. Only photo routes in controllers: `MemberProfileController.cs:61, 84, 96` (grep) |
| Master pages do not use Asia/Colombo | CONFIRMED | `MasterSubscriptionDetailPage.jsx:11` and `:16-18` (`toLocaleString('en-GB', …)`, no `timeZone`); `MasterSubscriptionsPage.jsx:28`; `MasterRequestsPage.jsx:26`; `MasterRequestDetailPage.jsx:15`. Compare `lib/colomboTime.js:10,45` |

---

## PART 2b — Additional findings

- **F2 detail:** `LoginService.cs:113-120` writes only to `IMemoryCache` (`AddMemoryCache`, `DependencyInjection.cs:59`). Counts are per process and lost on restart. A failure below 5 leaves no database trace (INFERRED for multi-instance: counts are not shared; this is an inference from in-process cache, not checked against deployment).
- **F3 detail:** `FailedLoginRateLimitMiddleware.cs:9` matches only `/api/admin/auth/login`. `LoginAttemptTracker.cs:9` is an in-memory dictionary. The only `RecordFailure` call is `AuthController.cs:50` (admin controller). Member login has per-account lockout only (5 failures, 20 min, `LoginService.cs:20-21`), which lets an attacker lock a known account. No IP limit exists for Member login: NOT FOUND (grep `RecordFailure|LoginAttemptTracker` across `BE`).
- **F4 detail:** the same Master (`companyIds` from mappings) sees dashboard totals for a company that includes subscriptions another Master approved, but the list shows only their own approvals. Behaviour is consistent with the code and inconsistent with each other.
- **F8 detail:** `MemberConfiguration.cs:30` — `HasQueryFilter(x => !x.IsDeleted)`. `MasterSubscriptionService.cs:48` and `:138` join `_db.Members`, so a deleted member's subscriptions disappear from the Master list without a message.
- **F11 detail:** `MasterActivationService.cs:155-165` — `SetupDefaultSubscription` only logs a warning and returns. A new Master therefore has no subscription until one is requested.
- **F12 detail:** `MasterActivationService.cs:171-187` uses `ExecuteUpdateAsync` for `DeclarantClaimedById` and `ConsigneeClaimedById`. No `SaveChanges`, so an interceptor-based logger would not see it.
- **F13 detail:** `MemberLoginSessionIssuer.cs:54` and `SessionCookieAuthHandler.cs:41` hard-code 8 h. No worker removes expired rows: NOT FOUND (grep `MemberLoginSession` in `BE/Cdns.Worker`, `BE/Cdns.Infrastructure/Sync`, and services).
- **F15 detail:** `LoginService.cs:122-129` (password) returns `InvalidCredentials` on the 5th failure; `:84-89` (eReg) returns `AccountLocked`.
- **F17 detail:** `CusDecService.cs:255-256` — `DisclaimAsync(long memberSubscriptionId, long cusDecId, CancellationToken)`. No reason. Matches the earlier memory note "2 missing columns (disclaim reason)".
- **F18:** `LoginUserActivityConfiguration.cs` and `AdminPortal/LoginUserActivity.cs` exist; NOT FOUND any writer (grep `LoginUserActivities` → DbSet and config only).
- **F21 (INFERRED):** activation's last step `IssueAsync` (`MasterActivationService.cs:151`) writes a login row, so first activation counts as a login in `member_user_login_details`. A login that needs eReg activation first (`LoginService.cs:95-101`) writes no row until activation completes.

---

## PART 3 — Plan

### A. Activity logging

**Shape**
- `BE/Cdns.Application/Interfaces/IMemberActivityLogger.cs`: `Task LogAsync(long memberId, string activity, object? details, CancellationToken ct)`. Never throws.
- `BE/Cdns.Infrastructure/Services/Activity/MemberActivityLogger.cs`: creates its own scope with `IServiceScopeFactory`, resolves a new `CdnsDbContext`, inserts one `MemberActivityLog`, and calls `SaveChanges`. Catches everything, logs a warning with `ILogger` (same pattern as `MemberLoginSessionIssuer.cs:74-77`).
- Separate context means the log row is never part of the action's transaction, so a logging failure cannot roll back or fail the action (addresses "must not break the action"). Trade-off: a crash between action commit and log write loses that entry. Accepted for this audit feature; decision G-10.
- Register in `DependencyInjection.cs` next to `ILoginService` (:74-75).

**Row content**
- `MemberId`: the **subject** member (the Member whose activity it is). For Master actions, the Master's id goes into `ActivityJson` as `actorMemberId`.
- `Activity` (≤200): short fixed code, e.g. `LoginSucceeded`, `LoginFailed`, `AccountLocked`, `LoginBlocked`, `Logout`, `PasswordChanged`, `PasswordResetRequested`, `PasswordResetVerified`, `PasswordReset`, `NotificationEmailChanged`, `SubscriptionRequested`, `SubscriptionRequestCancelled`, `SubscriptionApproved`, `SubscriptionRejected`, `SubscriptionDeactivated`, `CusDecClaimed`, `CusDecDisclaimed`, `CusDecCompleted`, `CusDecReopened`.
- `ActivityJson`: small JSON, no secrets. Allowed: `ip` (as in login detail), `userAgent` truncated to 256, `portal`, `requestId`, `subscriptionId`, `companyId`, `cusDecId`, `actorMemberId`, `oldEmailPresent` (bool), `reason` code (`InvalidCredentials`, `Locked`). Never: password, current/new password, OTP or activation code, activation token, session GUID, eReg response, email body, full email address of the old value (decision G-6).
- `StoredProcedureName` (≤300): legacy column. Proposed: the originating operation key, e.g. `AuthEndpoints.Login` (decision G-7).
- `LogDateTime`: set explicitly to `DateTimeOffset.UtcNow` in code. Do not rely on a database default (F14).

**Where it is called**

| Activity | Call site (file:line) | When |
|---|---|---|
| LoginSucceeded | `MemberLoginSessionIssuer.cs:65-72` (replace or alongside the login-detail insert) or after `LoginService.cs:137` | after session commit |
| LoginFailed | `LoginService.cs:111-130` (password), `:84-92` (eReg), `:49-50` only if member matches (G-1) | after the failing branch returns |
| AccountLocked / LoginBlocked | `LoginService.cs:122-127` (lock trip) and `:54-66` (blocked attempts) | after the write |
| Logout | `AuthEndpoints.cs:74-75` | before the session row is removed, read fields first |
| PasswordChanged | `ProfileService.cs:155` (after SaveChanges) | success only |
| PasswordResetRequested / Verified / PasswordReset | `PasswordResetService.cs:57`, `:92`, `:125` | after each SaveChanges |
| NotificationEmailChanged | `ProfileService.cs:188` (capture old value before :187) | after SaveChanges |
| SubscriptionRequested | `MemberSubscriptionRequestService.cs:190-191` (after commit, `:191`) | after commit |
| SubscriptionRequestCancelled | `MemberSubscriptionRequestService.cs:210` | after SaveChanges |
| SubscriptionApproved | `MasterSubscriptionRequestService.cs:302-303` (after COMMIT) | after commit; subject = request member |
| SubscriptionRejected | `MasterSubscriptionRequestService.cs:149` | after SaveChanges |
| SubscriptionDeactivated | `MasterSubscriptionService.cs:205` | after SaveChanges (history row already exists; activity row is a duplicate-by-design, G-11) |
| CusDecClaimed / Disclaimed / Completed / Reopened | `CusDecService.cs:247`, `:281`, `:321`, `:351` | after SaveChanges |
| Activation bulk claim | `MasterActivationService.cs:189` area | one row per CusDec is too noisy; propose one summary row (G-12) |

Each call is `await _activity.LogAsync(...)` after the action commits and never inside the transaction block.

**Tests (A)**: unit test with in-memory DB (the existing `TestHelpers.cs` uses `UseInMemoryDatabase`): logger writes a row; logger swallows an exception thrown by the context; no secret-named keys in JSON (assert the `ActivityJson` contains no `password`, `otp`, `token`, `sessionId`).

### B. Unusual activity: rules, data needed, recorded today?

Each rule is a query over existing rows where possible. Thresholds are defaults for you to change (G-8).

| Rule (default) | Data it needs | Recorded today? |
|---|---|---|
| R1 ≥3 failed logins for one account in 15 min | per-attempt failure with `member_id`, time | **No** (F2). Needs `LoginFailed` rows (plan A). |
| R2 Account locked (any lock in last 24 h) | lock event with time | **Partly**: only `member_users.is_wrong_attempt` + `last_login_attempt_date_time`, the latter overwritten on success (F5). Needs `AccountLocked` rows. |
| R3 Successful login between 00:00 and 05:00 Asia/Colombo | `member_user_login_details.login_date_time` (UTC) | **Yes** (success only). Convert to Colombo in query/service (`SriLankaTime`). |
| R4 Logins from ≥3 distinct IPs in 24 h | IP per successful login | **Yes** (`member_user_login_details.ip_address`); reliability depends on F20. |
| R5 ≥5 disclaims by one Member in 60 min | `cusdecs.*_disclaimed_by_id` + `*_disclaimed_date_time` | **Yes** (timestamps and actor per CusDec). Index check NOT CHECKED (CusDec configs not read). |
| R6 Password reset completed within 24 h of a lock | reset row + lock row | **No** for reset (only last-OTP timestamp); lock partly (F5). Needs plan A rows. |
| R7 Notification email changed within 24 h of password reset | email-change row with time and old value | **No** (F-row 1.4: old value overwritten). Needs `NotificationEmailChanged`. |
| R8 ≥3 subscription requests cancelled or rejected in 7 days | `subscription_requests` status + `respond_date_time` | **Yes** (`subscription_requests`, status and responder). |
| R9 Subscription deactivated ≥2 times in 30 days | `member_subscription_status_histories` | **Yes** (`CreatedDateTime`, `MasterMemberId`, comment). |

**Proposal:** compute R3, R4, R5, R8, R9 at query time from existing rows (no writes). Compute R1, R2, R6, R7 from plan A rows once written. Show flags on the Member list as a count plus a detail list.

### C. Who counts as a Member of the Master (proposed, per your rule)

- Company set: `CompanyMemberMappings` where `MemberId = masterId AND !IsDeleted` → `companyIds` (reuse `MasterCompanyIdsAsync`, `MasterSubscriptionRequestService.cs:435-440`). By company id, never TIN.
- Member set: distinct `MemberId` from `SubscriptionRequests` with `CompanyId ∈ companyIds` (all statuses, including Rejected and Cancelled) **union** `MemberSubscriptions` with `CompanyId ∈ companyIds`.
- Exclude members whose `MemberUsers.MemberType == CompanyMasterMember` (`MemberType.cs:3-6`).
- Exclude soft-deleted members (G-4).
- Result for a Master with no mapping: empty list (consistent with `RejectRequestAsync` returning `NotFound` when `companyIds` is empty, `MasterSubscriptionRequestService.cs:118-119`).

### D. Endpoints (Master-only, paginated, no N+1)

New controller `MasterMembersController` (`[Route("api/master/members")]`, `[Authorize(Policy = "MasterOnly")]`), so `MasterController` does not grow.

| Method | Route | Notes |
|---|---|---|
| GET | `/api/master/members` | `search` (name, email), `status`, `page`, `pageSize` (default 20, max 100, like `GetSubscriptionsAsync`). Returns member id, name, email, latest subscription status, subscription count, last successful login (from aggregate), open flags. |
| GET | `/api/master/members/{memberId}` | Member summary. **404** when the member is not in the Master's company set (never 403, so existence is not revealed). |
| GET | `/api/master/members/{memberId}/subscriptions` | Subscriptions with `CompanyId ∈ companyIds` (company scope, G-3), paged. |
| GET | `/api/master/members/{memberId}/logins` | `member_user_login_details`, newest first, page size 10/25/50 (copy admin rule in `AdminPortalController.cs:1375-1400`). |
| GET | `/api/master/members/{memberId}/activity` | `member_activity_logs` for that member, newest first, paged. Empty until plan A ships. |
| GET | `/api/master/members/flags` | Optional: members with ≥1 rule flag, paged. |

No N+1: the list is built with one query per page, using grouped subqueries (`GroupBy(member).Select(max(login))`, `GroupBy(member).Select(count)`) filtered by the page's member ids, then joined in memory. Detail uses one query per tab. Ownership check is a single `Where` on the company set, not a per-row lookup.

Tests (D): 404 for another company's member (both list and detail and subscriptions); 404 for a Member who is in no company; Masters excluded from list; deleted members excluded; paging clamps; no-mapping Master gets empty list.

### E. Frontend

- Replace `FE/App.jsx:236` ComingSoon with `MasterMembersPage` (list) and add `members/:memberId` → `MasterMemberDetailPage` (tabs: Subscriptions, Logins, Activity, Flags). Lazy-loaded like the other Master pages (`App.jsx:32-36`).
- Reuse `DataTable`, `DotPagination`, `Pill`, `EmptyState`, `PageHeader`, `Card`, `PageTransition`, `apiGet`, `usePortalChrome`, and the `master-subscriptions.css` look.
- Dates: use `colomboDateTime` / `colomboDayKey` from `lib/colomboTime.js` (fixes F10 on the new pages; separate change for existing pages, G-13).
- Activity and login IP: display per decision G-2.
- `FE` has no test script (`package.json` has `build` and `lint` only); verify with `npm run build` and `npm run lint`.

### F. Tests, build order, schema and index changes

**Build order (each step is small and separately verifiable)**
1. Logger service + interface + DI registration + unit tests (A). No call sites yet.
2. Wire Member login success, failed, locked and logout (`LoginService`, `MemberLoginSessionIssuer`, `AuthEndpoints`) + tests.
3. Wire password change, reset and email change (`ProfileService`, `PasswordResetService`) + tests.
4. Wire subscription request, cancel, approve, reject (`MemberSubscriptionRequestService`, `MasterSubscriptionRequestService`) + tests. Deactivate is already in history (log duplicate by decision).
5. Wire CusDec claim, disclaim, complete, reopen (`CusDecService`) + tests. Activation bulk claim: summary row (G-12).
6. Read endpoints: members list, detail, subscriptions (D) + tests (404 scope, masters excluded, deleted excluded, paging).
7. Logins and activity endpoints (D) + tests.
8. Rule flags (B), computed at query time for R3, R4, R5, R8, R9 first; R1, R2, R6, R7 after plan A has data.
9. Frontend list, detail, route swap (E). `npm run build` and `npm run lint`.

**Schema and index changes (described only; no migration written; each needs your explicit request per CLAUDE.md rule 3)**
- `member_user_login_details (member_id, login_date_time DESC)`: latest login per member and paged logins (F6).
- `member_activity_logs (member_id, log_date_time DESC)`: paged activity per member.
- `member_activity_logs (log_date_time)` (optional): retention job and time-window queries.
- `member_subscriptions (company_master_member_id)` only if approver scope is kept (F7). With company scope (G-3), an index on `(company_id, member_id)` is the one needed.
- `subscription_requests (company_id, member_id)`: list by company then member.
- `member_activity_logs.log_date_time`: make non-null with an application-set value; the database default `now()` is Postgres-only (F14).
- Failed-login rows: reuse `member_activity_logs` with `Activity = 'LoginFailed'` (no new table). A new `member_login_failures` table is the alternative (G-5).
- No new columns for disclaim reason in this plan (F17); it is a separate schema request if you want it.

**Tests**
- Backend (`BE/tests/Cdns.Infrastructure.Tests`, in-memory DB per `TestHelpers.cs`): logger, each wired action, each read endpoint's scope and paging. One `WebApplicationFactory` test exists (`NullCharacterQueryStringFilterTests.cs`), so endpoint-level tests can follow that pattern.
- Frontend: build and lint only.
- No test is run in this task.

**SQL Server readiness (rule for all new code)**
- No raw SQL. No `EF.Functions.ILike` (use `ToLower()` comparisons as in `MemberSubscriptionRequestService`/`MasterSubscriptionService` search, or `EF.Functions` only where both providers support it).
- No `now()`, no `citext`, no `UseIdentityByDefaultColumn` in new configurations beyond what the existing entities already use. Set timestamps in code.

### G. Decisions for you (each with a recommended default)

1. **Log failed logins for unknown usernames?** Default: **No.** Only log failures for accounts that exist (member_id set). Unknown-user rows would flood the table and leak which emails are registered.
2. **Show IP and user agent to a Master?** Default: **show login time and a short device label (browser/OS) only; IP hidden.** IPs are personal data about the Member; the admin page shows them, the Master page should not unless you decide otherwise.
3. **Subscriptions list scope: company or approver?** Default: **company** (matches the dashboard and F4). This changes the current Master list behaviour; approve before implementing.
4. **Soft-deleted members?** Default: **excluded** from list and detail (404), and from activity. Current behaviour already hides their subscriptions silently (F8); the default makes it explicit.
5. **Failed logins: reuse activity table or new table?** Default: **reuse `member_activity_logs`** (no schema change now); add an index only if the rule window queries are slow.
6. **Old email value in `ActivityJson` for email change?** Default: **store only that it changed (no value)**, not the old address. Keeps PII out of the log and the rule R7 still works.
7. **`StoredProcedureName` content?** Default: **originating operation key** (e.g. `AuthEndpoints.Login`), since no stored procedures exist.
8. **Unusual-activity thresholds:** defaults — R1 ≥3 failures / 15 min; R2 any lock in 24 h; R3 00:00–05:00 Colombo; R4 ≥3 IPs / 24 h; R5 ≥5 disclaims / 60 min; R6 reset within 24 h of a lock; R7 email change within 24 h of reset; R8 ≥3 cancelled/rejected / 7 days; R9 ≥2 deactivations / 30 days.
9. **Member IP limiter (F3):** add an IP limit for `/api/auth/login` too? Default: **yes, same thresholds as admin**, a separate change because it affects login behaviour.
10. **Log write timing:** default **after commit, separate DbContext, best-effort** (plan A). Alternative: same transaction as the action (atomic, but a logging failure would fail the action, which you ruled out).
11. **Deactivation logged twice (history table + activity)?** Default: **yes**, activity is the uniform timeline; history stays as the business record.
12. **Activation bulk claim:** default **one summary row** (`CusDecsClaimedOnActivation`, count in JSON), not one row per CusDec.
13. **Colombo formatting on existing Master pages (F10):** default **fix in a separate small change after the new pages**, so this feature does not change current screens.
14. **Activity retention:** default **365 days, purged by a worker job**, added after the first release. Not in the first build.
15. **Session cleanup (F13):** default **add a worker job for expired `member_login_sessions` (8 h)** as a separate task; out of scope here.
16. **Backfill from `member_user_login_details`?** Default: **no backfill**; the login-history tab reads the existing table directly.
17. **Pagination defaults:** members and subscriptions 20 (max 100); logins and activity 10/25/50 (admin rule).
18. **Who may see another Member's login history at all?** Default: **Master sees logins for their company's members only** (same scope rule as D).

---

## Coverage

Read in full unless marked. "Partial" = read by line ranges or by grep matches only.

| File | Lines | Read | Reason if not full |
|---|---|---|---|
| `BE/Cdns.Domain/Entities/MemberLoginTables/MemberActivityLog.cs` | 1-17 | full | |
| `BE/Cdns.Domain/Entities/MemberLoginTables/MemberUserLoginDetail.cs` | 1-15 | full | |
| `BE/Cdns.Domain/Entities/MemberLoginTables/MemberLoginSession.cs` | 1-16 | full | |
| `BE/Cdns.Domain/Entities/MemberLoginTables/MemberUser.cs` | 1-27 | full | |
| `BE/Cdns.Domain/Entities/MemberSignupTables/Member.cs` | 1-22 | full | |
| `BE/Cdns.Domain/Entities/CompanySubscriptionManagement/CompanyMemberMapping.cs` | 1-20 | full | |
| `BE/Cdns.Domain/Entities/CompanySubscriptionManagement/Company.cs` | 1-16 | full | |
| `BE/Cdns.Domain/Entities/CompanySubscriptionManagement/MemberSubscription.cs` | 1-57 | full | |
| `BE/Cdns.Domain/Entities/CompanySubscriptionManagement/SubscriptionRequest.cs` | 1-37 | full | |
| `BE/Cdns.Domain/Entities/CompanySubscriptionManagement/MemberSubscriptionStatusHistory.cs` | 1-28 | full | |
| `BE/Cdns.Domain/Enums/MemberType.cs` | 1-7 | full | |
| `BE/Cdns.Infrastructure/Persistence/Configurations/MemberLogin/MemberActivityLogConfiguration.cs` | 1-29 | full | |
| `BE/Cdns.Infrastructure/Persistence/Configurations/MemberLogin/MemberUserLoginDetailConfiguration.cs` | 1-31 | full | |
| `BE/Cdns.Infrastructure/Persistence/Configurations/MemberLogin/MemberLoginSessionConfiguration.cs` | 1-36 | full | |
| `BE/Cdns.Infrastructure/Persistence/Configurations/CompanySubscriptionManagement/CompanyMemberMappingConfiguration.cs` | 1-36 | full | |
| `BE/Cdns.Infrastructure/Persistence/Configurations/MemberSignup/MemberConfiguration.cs` | 26-30 | partial | grep for filter and index only |
| `BE/Cdns.Infrastructure/Persistence/Configurations/CompanySubscriptionManagement/MemberSubscriptionConfiguration.cs` | — | partial | grep only |
| `BE/Cdns.Infrastructure/Persistence/CdnsDbContext.cs` | 39, 44, 83 | partial | grep only |
| `BE/Cdns.Infrastructure/Persistence/UtcDateTimeOffsetInterceptor.cs` | 13-27 | partial | grep only |
| `BE/Cdns.Infrastructure/DependencyInjection.cs` | 47-59, 74-75 | partial | grep only |
| `BE/Cdns.Infrastructure/Services/Auth/LoginService.cs` | 1-141 | full | |
| `BE/Cdns.Infrastructure/Services/Auth/MemberLoginSessionIssuer.cs` | 1-81 | full | |
| `BE/Cdns.Infrastructure/Services/Auth/PasswordResetService.cs` | 1-131 | full | |
| `BE/Cdns.Infrastructure/Services/Auth/MasterActivationService.cs` | 1-193 | full | |
| `BE/Cdns.Infrastructure/Services/Profile/ProfileService.cs` | 21-237 | partial | ranges 84-157, 159-191, 228-237; grep for the rest |
| `BE/Cdns.Infrastructure/Services/Subscriptions/MemberSubscriptionRequestService.cs` | 121-215 | partial | ranges; grep for `LookupCompanyByTinAsync` :108 |
| `BE/Cdns.Infrastructure/Services/Subscriptions/MasterSubscriptionRequestService.cs` | 33-63, 113-151, 208-345, 435-446 | partial | ranges; grep for the rest |
| `BE/Cdns.Infrastructure/Services/Subscriptions/MasterSubscriptionService.cs` | 29-60, 128-210 | partial | ranges; grep for the rest |
| `BE/Cdns.Infrastructure/Services/Cusdec/CusDecService.cs` | 222-356, 255-262 | partial | grep for claim/disclaim/complete/reopen line numbers; full bodies of the four actions not read |
| `BE/Cdns.Infrastructure/Services/Dashboard/CompanyDashboardService.cs` | 41-55 | partial | grep |
| `BE/Cdns.Infrastructure/Services/SignupService.cs` | 130-150 | partial | range |
| `BE/Cdns.Infrastructure/Services/ColomboBusinessClock.cs` | 1-25 | partial | grep |
| `BE/Cdns.Infrastructure/Services/Subscriptions/…` (`MemberSubscriptionService`, `MemberSubscriptionKeyService`) | — | not read | not in the write path of the plan |
| `BE/Cdns.Infrastructure/Services/Profile/ProfileService.cs` (photo upload/delete) | 194-223 | partial | grep only |
| `BE/Cdns.Api/Endpoints/Auth/AuthEndpoints.cs` | 14-84 | full (of route block) | |
| `BE/Cdns.Api/Endpoints/Auth/TurnstileEndpointFilter.cs`, `TurnstileCheck.cs` | — | partial | grep for DB and log references only |
| `BE/Cdns.Api/Controllers/AuthController.cs` | 1-80 | partial | admin login; `RecordFailure` at :50 |
| `BE/Cdns.Api/Middleware/LoginAttemptTracker.cs` | 1-79 | full | |
| `BE/Cdns.Api/Middleware/FailedLoginRateLimitMiddleware.cs` | 1-25 | full | |
| `BE/Cdns.Api/Authentication/SessionCookieAuthHandler.cs` | 1-64 | full | |
| `BE/Cdns.Api/Controllers/MemberProfileController.cs` | 1-110 | full (of route block) | |
| `BE/Cdns.Api/Controllers/MasterController.cs` | 1-175 | partial | 1-60 and 128-175 read; 60-128 by grep |
| `BE/Cdns.Api/Controllers/MemberController.cs`, `CusDecController.cs`, `CompanyController.cs` | — | partial | routes by grep only |
| `BE/Cdns.Api/Controllers/AdminPortalController.cs` | 1375-1440, 2429, 2537, 2600-2625, 3400-3412 | partial | ranges and grep |
| `BE/Cdns.Api/Program.cs` | 20-30, 77-82, 135-164, 168-188 | partial | ranges and grep |
| `BE/Cdns.Application/Interfaces/ICurrentUser.cs`, `IBusinessClock.cs` | 1-22 | full (ICurrentUser), partial (IBusinessClock, grep) | |
| `BE/Cdns.Api/Authentication/CurrentUser.cs` | 1-40 | partial | |
| `BE/Cdns.Infrastructure/Migrations/20261122133116_InitialSchema.cs` | 464-484, 510-529, 1238-1244, 1386-1449, 1485-1490 | partial (read-only) | ranges and grep; no migration was edited or added |
| `BE/Cdns.Infrastructure/Migrations/CdnsDbContextModelSnapshot.cs` | 620-630, 765-835 | partial (read-only) | grep |
| `BE/tests/**` | — | partial | grep for writers, `UseInMemoryDatabase`, `WebApplicationFactory` |
| `FE/App.jsx` | 1-36, 44-64, 120-260 | partial | grep and ranges |
| `FE/components/portal/PortalLayout.jsx` | 20-70 | partial | grep |
| `FE/components/portal/portalChrome.js` | — | partial | grep |
| `FE/pages/portal/ComingSoon.jsx` | 1-16 | full | |
| `FE/components/ui/index.js` | 1-11 | full | |
| `FE/components/ui/DataTable.jsx` | 1-40 | partial | |
| `FE/components/ui/DotPagination.jsx`, `Pill.jsx`, `PageHeader.jsx`, `EmptyState.jsx`, `StatTile.jsx` | — | partial | signatures by grep |
| `FE/lib/colomboTime.js` | — | partial | grep |
| `FE/pages/company/subscriptions/MasterSubscriptionsPage.jsx` | 1-40 | partial | |
| `FE/pages/company/subscriptions/MasterSubscriptionDetailPage.jsx` | 1-20 | partial | grep for the rest |
| `docs/audit/RULES.md` | 1-13 | full | |
| `docs/audit/02-services-data.md`, `docs/parity/rewrite-asycuda-and-logic-inventory.md`, `docs/fk-audit-report.md` | — | partial | grep only (cross-check) |

Not opened, by rule: `.env` files, `appsettings.Development.json`, user secrets, any database.
