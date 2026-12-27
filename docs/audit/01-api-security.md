# 01 — Backend API & Security Audit

**Audit part 2 of 6 — read-only. No changes made.**

Branch: `feature/QA-Testing`
Commit: `4792955f96869d055a762e0fca204c08071e4d40`

---

## A. Controller and Endpoint Review

### A.1 — Auth Minimal-API Endpoints (`AuthEndpoints.cs`)

#### `POST /api/auth/login`

**Purpose:** Validates credentials and issues a session cookie.

**Request fields:** `LoginRequest(string UserName, string Password)` — no null/length guard at the HTTP layer; `ILoginService.LoginAsync` does not validate either. Empty strings hit the DB query, return `InvalidCredentials`.

**Authorization:** Anonymous.

**User/company scoping:** `LoginService.cs:34-36` — `FirstOrDefaultAsync(u => u.UserName == userName)`. Scoped to the matching username row only.

**Subscription check:** N/A.

**Writes:** `MemberLoginSession` row created on success (`MemberLoginSessionIssuer.cs:35-41`). `MemberUserLoginDetail` row written best-effort. `IsWrongAttempt` and `LastLoginAttemptDateTime` updated on lockout.

**Transaction / concurrency:** No explicit transaction. Two saves for session + login detail are independent. A partial failure on the login-detail write is logged and swallowed (`MemberLoginSessionIssuer.cs:76`).

**Lockout:** Each attempt is reserved on `member_users` (`password_attempts_used`, `password_attempt_window_start`) by one conditional UPDATE in `LoginLockoutStore`, before the password is checked or eReg is called. At most 5 attempts are allowed per 20-minute window, counted from the window's first attempt. When the fifth fails, `IsWrongAttempt` is set. Further attempts are refused without a password check, also while the five are still being checked. The lock expires after 20 minutes. `member_activity_logs` is history only.

**Status / error codes:** 200 `{type:"success"}`, 200 `{type:"masterActivationRequired"}`, 401 `{code:"AccountLocked"}`, 401 `{code:"InvalidCredentials"}`, 500 on unexpected path.

**Response fields:** `portal` ("Company" or "Member") — safe. For master activation: `activationToken` (GlobalIdentity GUID) — safe, opaque.

**Cookie flags:** `HttpOnly=true`, `Secure=!isDevelopment`, `SameSite=Lax`, `Expires=+8h` — set in `MemberLoginSessionIssuer.cs:49-55`.

---

#### `POST /api/auth/login/verify-otp` and `POST /api/auth/login/resend-otp`

**Purpose:** Second sign-in step, when `IsActiveOtp` is on. Login then answers `otpRequired` with a ticket, and no session or cookie exists until the emailed code is right. Added 27 Dec 2026.

**Authorization:** Anonymous, with the random, single-use ticket from login (20 minutes, sent in the body only).

**Brute-force:** A wrong code uses one attempt of the counter shared with passwords, so signing in again gives no extra tries. Account status and lock are checked again before the session is created.

---

#### `GET /api/auth/me`

**Purpose:** Returns the signed-in user's profile summary and `hasProfileImage` flag.

**Authorization:** `.RequireAuthorization()` — requires any authenticated user.

**User scoping:** `AuthEndpoints.cs:40-45` — `FirstOrDefaultAsync(u => u.MemberId == memberId)` where `memberId` comes from the authenticated claim. Correctly scoped.

**Writes:** None.

**Response fields:** `userName`, `firstName`, `lastName`, `memberType`, `portal`, `hasProfileImage` — no sensitive data (password hash, salt, NIC not included). CONFIRMED.

---

#### `POST /api/auth/logout`

**Purpose:** Deletes the session row and clears the cookie.

**Authorization:** Anonymous. Any caller (including unauthenticated) can call logout. A CSRF attack on this endpoint only forces a logout — not a data mutation. Acceptable.

**User scoping:** `AuthEndpoints.cs:65-67` — session looked up by the cookie value. No cross-user risk.

**Writes:** `MemberLoginSession` row removed.

**Double-logout:** If the session does not exist, `Cookies.Delete("session_id")` still fires. No error returned. Idempotent.

---

#### `POST /api/auth/master-activation/profile`

**Purpose:** Populates FirstName, LastName, Mobile, NIC, Designation for a master during activation flow.

**Authorization:** Anonymous. Token validated by `GlobalIdentity` lookup in `MasterActivationService.cs:48-55`.

**Token validation:** Checks `GlobalIdentity == activationToken`, `MemberType == CompanyMasterMember`, `RequiredEregVerification == true` — prevents non-masters from using this endpoint.

**Writes:** Updates `Member` row for the matching master. No session issued here.

**Validation:** `ProfileValidator.ValidateProfile` runs before DB access (`MasterActivationService.cs:44-46`). Field-level errors (code + field) are returned as 400.

**Token reuse:** The token remains valid until `SetPasswordAsync` flips `RequiredEregVerification = false`. Profile can be re-submitted multiple times without side effects (each call is idempotent for the data written).

---

#### `POST /api/auth/master-activation/password`

**Purpose:** Sets the master's initial password, activates the account, claims CusDecs, and issues a session.

**Authorization:** Anonymous. Token validated in service.

**Writes:** Password hash + salt, `RequiredEregVerification = false`, `UserStatusType = Active`, CusDec claim updates, session. All wrapped in a single DB transaction (`MasterActivationService.cs:89-115`). Session issued **after** commit — if `IssueAsync` fails, master is activated but must log in manually.

**Transaction:** `BeginTransactionAsync` → `CommitAsync`. CusDec claim and profile activation are atomic. CONFIRMED.

**Password policy:** `PasswordPolicy.IsValid` enforced (`MasterActivationService.cs:82-83`).

---

#### `POST /api/auth/password-reset/forgot-password`

**Purpose:** Sends a 6-digit OTP to the user's email.

**Authorization:** Anonymous.

**Enumeration protection:** `AuthEndpoints.cs:128-130` — always returns `200 {sent:true}` regardless of whether the user exists. CONFIRMED.

**OTP generation:** `RandomNumberGenerator.GetInt32(100_000, 1_000_000)` — cryptographically random, range [100000, 999999]. CONFIRMED.

**OTP delivery:** Emailed by `MailService`. The code is held only in memory, as a salted hash; `ActivationCode` is set to 0 (empty). `LastOtpGeneratedDateTime` is still written and does not decide whether a code is valid. `IsActiveOtp` is not touched. Updated 27 Dec 2026.

**OTP expiry:** 10 minutes. See **API-1** (resolved).

---

#### `POST /api/auth/password-reset/verify-otp`

**Purpose:** Verifies the OTP without resetting the password (standalone step, not called by the frontend).

**Authorization:** Anonymous.

**Brute-force:** No attempt counter, no lockout — see **API-2**.

**OTP consumption:** Does NOT consume the OTP on success — only clears `IsWrongAttempt`. OTP remains valid for `reset-password`.

---

#### `POST /api/auth/password-reset/reset-password`

**Purpose:** Verifies OTP inline and sets new password, invalidates all sessions.

**Authorization:** Anonymous.

**Brute-force:** No attempt counter, no lockout — see **API-2**.

**Password policy:** `PasswordPolicy.IsValid` enforced.

**Session invalidation:** Removes all `MemberLoginSession` rows for the user before saving the new password (`PasswordResetService.cs:84-87`). CONFIRMED.

**OTP consumption:** A correct code is removed from memory when it is used. `IsActiveOtp` is not touched.

**Error collapsing:** Both `InvalidOtp` and `UserNotFound` return `400 {code:"InvalidOtp"}` — prevents username enumeration. CONFIRMED.

---

### A.2 — Dev Endpoints (`DevSubscriptionEndpoints.cs`)

#### `POST /api/dev/subscriptions/rekey`

**Purpose:** Backfills HMAC key for `member_subscriptions` rows that have no key.

**Authorization:** `.RequireAuthorization()` — any authenticated user (Member or Master). Not scoped to an admin role — see **API-14**.

**Registration:** Only in Development (`Program.cs:136`).

**Writes:** Updates `Key` column on matching rows. Skips rows with null `ExpiryDate`. CONFIRMED.

**Double-submit:** Idempotent — `Where(s => s.Key == null || s.Key == "")` skips already-keyed rows.

---

### A.3 — Signup Controller (`SignupController.cs`)

#### `POST /api/signup/verify-tin`

**Purpose:** Checks TIN eligibility for new signup.

**Authorization:** Anonymous.

**SQL:** `GetTinStatusAsync` calls `SqlQueryRaw<int>("SELECT check_tin_signup_status({0}) AS \"Value\"", tin)`. The `{0}` placeholder is an EF parameterized value (not string interpolation). No SQL injection. CONFIRMED.

**Enumeration:** Returns distinct error codes per status (`CompanyNotActivated`, `InvalidTin`, etc.). Callers can determine company registration state from the response.

---

#### `POST /api/signup/register`

**Purpose:** Validates all signup fields, checks for duplicate accounts, creates `TemporaryMember` with OTP.

**Authorization:** Anonymous.

**Validation:** `ProfileValidator.ValidateSignup` (field + format validation) → TIN gate → email duplicate checks. CONFIRMED.

**OTP generation:** `RandomNumberGenerator.GetInt32(100_000, 1_000_000)`. CONFIRMED.

**OTP delivery:** Emailed by `MailService`. The code is held only in memory; `OneTimePassword` stays empty. See **API-5** (resolved).

**OTP expiry:** 10 minutes. See **API-1** (resolved).

**Duplicate handling:** Soft-deletes stale `TemporaryMember` rows for the same email before creating a new one, so only one live signup session per email. CONFIRMED.

---

#### `POST /api/signup/verify-otp`

**Purpose:** Verifies the signup OTP and grants a 15-minute, single-use ticket (`AuthTicketStore.SignupVerified`), held in memory. Nothing is written to the database.

**Authorization:** Anonymous.

**Token scope:** Lookup by `GlobalIdentity` string + `IsDeleted == false`. Only live sessions match.

**Brute-force:** No attempt counter, no lockout — see **API-2**.

---

#### `POST /api/signup/set-password`

**Purpose:** Creates `Member` and `MemberUser` from verified `TemporaryMember`, issues session.

**Authorization:** Anonymous.

**OTP verification gate:** Refused without the verified, unexpired ticket. `OneTimePassword` is no longer read. Updated 24 Dec 2026.

**Password policy:** `PasswordPolicy.IsValid` enforced.

**Initial user state:** New `MemberUser` created with `IsActiveOtp = false`: sign-in codes are off until the member turns them on in Settings. Updated 27 Dec 2026.

---

### A.4 — Member Controller (`MemberController.cs`)

**Authorization:** `[Authorize(Policy = "MemberOnly")]` — requires `MemberType == "Member"` claim. CONFIRMED.

#### `GET /api/member/dashboard-summary`

**User scoping:** `MemberDashboardService.GetSummaryAsync` — all queries filter by `s.MemberId == memberId` from `ICurrentUser`. CONFIRMED.

**Writes:** None.

---

#### `GET /api/member/notifications/unread-count`

**User scoping:** `DashboardSupport.UnreadNotificationCountAsync` — `n.MemberId == memberId`. CONFIRMED.

---

#### `GET /api/member/subscriptions`

**User scoping:** `MemberSubscriptionService.GetActiveSubscriptionsAsync` — `s.MemberId == memberId` with full subscription access gate (status, expiry, company, HMAC). CONFIRMED.

---

#### `GET /api/member/subscription-requests`

**User scoping:** `r.MemberId == memberId` in `MemberSubscriptionRequestService.GetRequestsAsync`. CONFIRMED.

**Pagination:** `pageSize` clamped to [1, 100] (`MemberSubscriptionRequestService.cs:27`).

---

#### `GET /api/member/subscription-requests/{id}`

**User scoping:** `r.SubscriptionRequestId == requestId && r.MemberId == memberId`. Returns 404 (not 403) for another user's request. No enumeration risk. CONFIRMED.

---

#### `GET /api/member/companies/lookup`

**Purpose:** Looks up a company by TIN prefix for the new-request form.

**User scoping:** No per-user company filter — returns any non-deleted company matching the TIN prefix. This is intentional (members need to find companies to request subscriptions). No sensitive company data exposed; only `CompanyId`, `CompanyName`, `TinNumber`. CONFIRMED.

---

#### `POST /api/member/subscription-requests`

**User scoping:** Service injects `memberId` from `ICurrentUser` — the caller cannot spoof a different member. CONFIRMED.

**Duplicate-pending check:** `AnyAsync(r => r.MemberId == memberId && r.CompanyId == companyId && r.SubscriptionTypeEnum == subscriptionType && r.SubscriptionRequestStatusEnum == Pending)`. CONFIRMED.

**Transaction:** `BeginTransactionAsync` → `CommitAsync`. Notifications written inside same transaction. CONFIRMED.

---

#### `POST /api/member/subscription-requests/{id}/cancel`

**User scoping:** `MemberSubscriptionRequestService.CancelRequestAsync:200-204` — `FirstOrDefaultAsync(r => r.SubscriptionRequestId == requestId && r.IsDeleted != true)` then checks `request.MemberId != memberId`. Returns `NotFound` for another user's request. CONFIRMED.

**State check:** Only `Pending` requests can be cancelled (`SubscriptionRequestStatusEnum != Pending` → `NotCancellable`). CONFIRMED.

---

### A.5 — Company Controller (`CompanyController.cs`)

**Authorization:** `[Authorize(Policy = "MasterOnly")]` — requires `MemberType == "CompanyMasterMember"`. CONFIRMED.

#### `GET /api/company/dashboard-summary`

**User scoping:** `CompanyDashboardService.GetSummaryAsync` scopes via `CompanyMemberMappings` to only companies the authenticated master administers. CONFIRMED.

---

#### `GET /api/company/notifications/unread-count`

**User scoping:** `DashboardSupport.UnreadNotificationCountAsync` — `n.MemberId == masterId`. CONFIRMED.

---

### A.6 — Master Controller (`MasterController.cs`)

**Authorization:** `[Authorize(Policy = "MasterOnly")]`. CONFIRMED.

#### `GET /api/master/subscription-requests` and `GET /api/master/subscription-requests/pending`

**User scoping:** `MasterSubscriptionRequestService.QueryRequestsAsync` — `MasterCompanyIdsAsync(masterId)` restricts to companies the master is mapped to. `r.MemberId != masterId` excludes the master's own self-created requests from the main list. CONFIRMED.

**Pagination:** `pageSize` clamped to [1, 100]. CONFIRMED.

---

#### `POST /api/master/subscription-requests` (self-create)

**User scoping:** Company ID resolved from `MasterCompanyIdsAsync(masterId).OrderBy(id).First()` — always the master's own company.

**Transaction:** `BeginTransactionAsync` → `CommitAsync`. CONFIRMED.

---

#### `GET /api/master/subscription-requests/{id}`

**User scoping:** `companyIds.Contains(r.CompanyId.Value) && r.MemberId != masterId` — scoped to master's companies, excludes the master's own requests. CONFIRMED.

---

#### `POST /api/master/subscription-requests/{id}/reject`

**User scoping:** `companyIds.Contains(r.CompanyId.Value) && r.MemberId != masterId`. CONFIRMED.

**State check:** Only `Pending` requests can be rejected. Returns `NotPending` (409) otherwise. CONFIRMED.

**Writes:** `SubscriptionRequestStatusEnum = Rejected`, `ResponderComment`, `RespondDateTime`, `ResponderId`. Notification to requesting member. CONFIRMED.

**Transaction:** No transaction wrapping around the reject — single `SaveChangesAsync`. Notification and status update are in the same call but not in a transaction. This is a **Low** reliability concern (failure between status and notification writes would leave an inconsistent state).

---

#### `GET /api/master/subscription-requests/{id}/plans`

**User scoping:** `companyIds.Contains(r.CompanyId.Value)` — includes master's own requests (no `r.MemberId != masterId` exclusion here, intentional for plan picker). CONFIRMED.

**Non-pending:** Returns empty plan list (not 404) for non-pending requests. CONFIRMED.

---

#### `POST /api/master/subscription-requests/{id}/approve`

**User scoping:** `companyIds.Contains(r.CompanyId.Value)` — same as plans. Can approve own self-request.

**Type mismatch check:** For non-self requests, plan type must match request type. For self-requests, plan type overrides request type. CONFIRMED at `MasterSubscriptionRequestService.cs:239-240`.

**Transaction:** `BeginTransactionAsync` → `CommitAsync`. Subscription, HMAC key, approval, notification in one transaction. CONFIRMED.

**HMAC key:** `_keyService.Generate(subscription)` called after DB save so `MemberSubscriptionId` is known. CONFIRMED.

---

#### `GET /api/master/subscriptions`

**User scoping:** `s.CompanyMasterMemberId == masterId` — only subscriptions this master personally approved. A second master on the same company **cannot see** subscriptions approved by the first master. This may be a functional gap but is not a security issue.

**Pagination:** `pageSize` clamped to [1, 100]. CONFIRMED.

---

#### `GET /api/master/subscriptions/{id}`

**User scoping:** `s.MemberSubscriptionId == memberSubscriptionId && s.CompanyMasterMemberId == masterId`. Returns `null` → 404 for other masters' subscriptions. CONFIRMED.

---

#### `POST /api/master/subscriptions/{id}/deactivate`

**User scoping:** `s.MemberSubscriptionId == memberSubscriptionId && s.CompanyMasterMemberId == masterId`. CONFIRMED.

**State check:** Only `Activate` subscriptions can be deactivated. Returns `NotActive` (409) otherwise. CONFIRMED.

**Writes:** Status updated, `MemberSubscriptionStatusHistory` row added.

**Transaction:** No transaction wrapping — single `SaveChangesAsync`. Deactivation status and history row saved together (EF change tracker groups them). No separate notification sent here.

---

### A.7 — MemberProfile Controller (`MemberProfileController.cs`)

**Authorization:** `[Authorize(Policy = "MemberOrMaster")]` — both roles. CONFIRMED.

**Route:** Served under BOTH `/api/member/profile` and `/api/company/profile`. The service scopes by `ICurrentUser.MemberId`, so a master calling `/api/member/profile` and `/api/company/profile` reaches the same data — their own. No cross-user risk.

#### `GET /api/member/profile` / `GET /api/company/profile`

**User scoping:** `ProfileService.LoadMemberUserAsync` — `u.MemberId == _currentUser.MemberId`. CONFIRMED.

**Response:** Returns `MemberId`, `FirstName`, `LastName`, `UserName` (email), `Mobile`, `NIC`, `Designation`, `NotificationEmail`, `effectiveNotificationEmail`, `hasProfileImage`, `memberType`. NIC is included in the profile response — this is PII. No password hash/salt exposed. CONFIRMED.

---

#### `POST /api/member/profile/change-password`

**User scoping:** `LoadMemberUserAsync` scoped to current user. CONFIRMED.

**Lockout:** Uses the same attempt counter on `member_users` as `LoginService` (`ILoginLockoutStore`), reserved before `CurrentPassword` is checked. The fifth failure locks the account and returns 423. A correct current password with a weak or unchanged new one gives the attempt back. CONFIRMED.

**Other-session invalidation:** `ProfileService.cs:148-153` — removes all sessions except the current one. CONFIRMED.

**Current == new check:** `ProfileService.cs:130-131` — rejects same-as-current password. CONFIRMED.

---

#### `PUT /api/member/profile/notification-email`

**User scoping:** `LoadMemberUserAsync`. CONFIRMED.

**Validation:** Empty/null clears the field. Non-empty: length ≤ 254, `MailAddress` parse + round-trip equality check. CONFIRMED.

---

#### `POST /api/member/profile/photo`

**Request size:** `[RequestSizeLimit(2_621_440)]` (~2.5 MB). Service enforces 2 MB logical max.

**Type check:** `ImageSniffer.Detect` checks magic bytes (JPEG `FF D8 FF`, PNG `89 50 4E 47...`, WEBP `RIFF...WEBP`). Client-supplied file name/MIME type is ignored. CONFIRMED.

**Path traversal:** `FileSystemProfileImageStorage.ResolveInside` checks for `/`, `\`, `..` before path resolution, then verifies the resolved path starts with the folder root. CONFIRMED.

**File naming:** `{memberId}_{Guid:N}.{ext}` — member-scoped, no user-controlled characters. CONFIRMED.

---

#### `GET /api/member/profile/photo`

**User scoping:** `_storage.ReadAsync(memberId, member.ProfileImage, ct)` — `ReadAsync` calls `IsManaged(memberId, fileName)` which checks the filename pattern `^{memberId}_[0-9a-fA-F]{32}\.(jpg|png|webp)$`. A member can only read their own image. CONFIRMED.

**Response headers:** `X-Content-Type-Options: nosniff` and `Cache-Control: private, no-cache` set per-request. CONFIRMED at `MemberProfileController.cs:90-91`.

---

#### `DELETE /api/member/profile/photo`

**User scoping:** `LoadMemberUserAsync`. Clears `ProfileImage` field and deletes the managed file. CONFIRMED.

---

### A.8 — MemberNotifications Controller (`MemberNotificationsController.cs`)

**Authorization:** `MemberOrMaster`.

#### `GET /api/member/notifications`

**User scoping:** `n.MemberId == memberId`. CONFIRMED.

**Pagination:** `pageSize` capped at 50 (`NotificationService.cs:29`). CONFIRMED.

---

#### `POST /api/member/notifications/mark-all-read`

**User scoping:** `n.MemberId == memberId && !n.IsDeleted && !n.IsSeen`. CONFIRMED.

**Returns:** `{ unread: 0 }` always (since all were just marked read). Technically correct.

---

### A.9 — MemberSupport Controller (`MemberSupportController.cs`)

**Authorization:** `MemberOrMaster`.

#### `GET /api/member/support`

**Data source:** Static JSON files served from `Support/` directory, cached in memory (`SupportContentCache` singleton). No DB access.

**User scoping:** `_support.GetSupportTree()` picks the member or master tree based on `_currentUser.MemberType`. No per-user data returned.

**Config exposure:** `_configuration["Cdns:Support:Phone"]` returns a support phone number from appsettings. This is a static value from the tracked `appsettings.json` (value: `"011 222 1794"`). No sensitive data.

---

### A.10 — CusDec Controller (`CusDecController.cs`)

**Authorization:** `[Authorize(Policy = "MemberOrMaster")]`. Both roles.

**Subscription access gate:** Every endpoint calls `ResolveSubscriptionAsync(subId)` which:
1. Checks `MemberId == _currentUser.MemberId` (ownership — returns 404 for non-owned).
2. Runs `SubscriptionAccessService.CheckAsync` (Inactive, Expired, CompanyInactive, KeyMissing, KeyMismatch).

**Access failure mapping:** `NotFound` → 404, all other codes → 403. The 404 for not-owned subscriptions prevents enumeration of valid subscription IDs. CONFIRMED.

#### `GET /api/cusdec/subscriptions`

**Returns:** Usable subscriptions for the current user. Filtered by usability SQL rule + HMAC verification. CONFIRMED.

---

#### `GET /api/cusdec/{subId}`

**CusDec scoping:** `SideScoped(sub)` — `c.DeclarantCompanyId == sub.CompanyId` or `c.ConsigneeCompanyId == sub.CompanyId`. Scoped to the subscription's company side. CONFIRMED.

---

#### `GET /api/cusdec/{subId}/cusdecs`

**PageSize:** Clamped to [1, 100] (`CusDecService.cs:124`). CONFIRMED.

**Filter inputs:** All string filters (search, office, TIN, cusDecNumber) are EF-parameterized. No SQL injection. CONFIRMED.

**TIN filter:** Max length 20 enforced (`CusDecService.cs:145-147`). CONFIRMED.

---

#### `POST /api/cusdec/{subId}/cusdecs/{id}/acknowledge`

**AcknowledgementOnly check:** None in `CusDecService.AcknowledgeAsync`. Acknowledge is the intended primary action for AcknowledgementOnly plans, so allowing it is correct.

**CusDec ownership:** `BelongsToSubscription(cusDec, sub, isDeclarant)` checks `sideCompanyId == sub.CompanyId`. CONFIRMED.

**State machine:** Idempotent — first call writes, subsequent calls are no-ops. Returns current item state.

---

#### `POST /api/cusdec/{subId}/cusdecs/{id}/disclaim`

**AcknowledgementOnly check:** **MISSING.** `DisclaimAsync` uses `ResolveSubscriptionAsync` which does not check AcknowledgementOnly. An AcknowledgementOnly plan holder can disclaim via direct API call. See **API-3**.

**State machine:** Permanent — once disclaimed, cannot be overwritten (re-disclaim is a no-op). AlreadyClaimed (409) if claimed-and-not-disclaimed.

---

#### `POST /api/cusdec/{subId}/cusdecs/{id}/complete`

**AcknowledgementOnly check:** **MISSING.** See **API-3**.

**State machine:** Idempotent. `NotClaimed` (409) if not yet claimed.

---

#### `POST /api/cusdec/{subId}/cusdecs/{id}/reopen`

**AcknowledgementOnly check:** **MISSING.** See **API-3**.

**State machine:** Clears `CompletedById` + `CompletedDateTime` if set. No-op if not completed.

---

#### `GET /api/cusdec/{subId}/cusdecs/{id}`

**CusDec scoping:** Uses `SideScoped(sub).FirstOrDefaultAsync(c => c.CusDecId == cusDecId)` — returns NotFound (404) for a CusDec not belonging to the company. CONFIRMED.

**Item cap:** 1,000 items loaded from `CusDecItems`. Truncated flag returned if more exist.

---

#### `GET /api/cusdec/{subId}/cusdecs/{id}/timeline`

**Access condition:** Timeline is only returned if the caller has claimed and not disclaimed the CusDec (consistent with the UI). Unclaimed/disclaimed → 404. CONFIRMED.

**Row cap:** 500 visible rows after filtering hidden codes. CONFIRMED.

---

#### `GET /api/cusdec/{subId}/offices`

**Scoping:** Returns distinct `OfficeCode` values from CusDecs under the subscription's company side. CONFIRMED.

---

### A.11 — Container Controller (`ContainerController.cs`)

**Authorization:** `MemberOrMaster`.

**AcknowledgementOnly block:** All three container endpoints call `ResolveGatedAsync` which explicitly checks `SubscriptionActionTypeEnum == OnlyForAcknowledgement` and returns 403 `SubscriptionAcknowledgementOnly`. CONFIRMED at `ContainerService.cs:278-281`.

#### `GET /api/cusdec/{subId}/containers`

**Container scoping:** `ContainersScopedTo(sub)` — joins `CusDecContainer` → `CusDec` → filters by `CompanyId`, `ClaimedById != null`, `DisclaimedById == null`. Only acknowledged-not-disclaimed CusDecs' containers are visible. CONFIRMED.

**PageSize:** Clamped to [1, 50] (`ContainerService.cs:46`). CONFIRMED.

---

#### `GET /api/cusdec/{subId}/containers/{containerId}`

**Scoping:** `ContainersScopedTo(sub).Where(c.CusDecContainerId == containerId)`. Returns 404 for containers not in scope. CONFIRMED.

---

#### `GET /api/cusdec/{subId}/containers/{containerId}/status`

**Scoping:** `ContainersScopedTo(sub).AnyAsync(c => c.CusDecContainerId == containerId)` — existence check before loading history. CONFIRMED.

**Row count:** All rows loaded (no cap). Very large container history could be a performance concern for unusual cases but no security risk.

---

### A.12 — `/health` Endpoint

**Authorization:** None. Registered via `MapHealthChecks("/health")`. Returns 200 / 503 based on health check results.

**Registered health checks:** `AddHealthChecks()` with no custom checks added. Returns 200 Healthy trivially. See **API-13**.

---

---

## B. Access Matrix

| Endpoint | Anonymous | Member | Master | Another user's record | Another company's record | Expired sub | Inactive sub | Invalid HMAC key | AcknowledgementOnly plan |
|----------|-----------|--------|--------|----------------------|--------------------------|-------------|--------------|------------------|--------------------------|
| `POST /api/auth/login` | allowed | allowed | allowed | N/A | N/A | N/A | InvalidCredentials (401) | N/A | N/A |
| `GET /api/auth/me` | 401 | allowed | allowed | N/A | N/A | N/A | N/A | N/A | N/A |
| `POST /api/auth/logout` | allowed (cookie cleared, no session deleted) | allowed | allowed | N/A | N/A | N/A | N/A | N/A | N/A |
| `POST /api/auth/master-activation/profile` | allowed (token gates) | allowed (token gates) | allowed (token gates) | token-scoped (NotFound) | N/A | N/A | N/A | N/A | N/A |
| `POST /api/auth/master-activation/password` | allowed (token gates) | allowed (token gates) | allowed (token gates) | token-scoped (NotFound) | N/A | N/A | N/A | N/A | N/A |
| `POST /api/auth/password-reset/forgot-password` | allowed | allowed | allowed | always 200 | N/A | N/A | N/A | N/A | N/A |
| `POST /api/auth/password-reset/verify-otp` | allowed | allowed | allowed | invalid OTP returned | N/A | N/A | N/A | N/A | N/A |
| `POST /api/auth/password-reset/reset-password` | allowed | allowed | allowed | InvalidOtp (400) | N/A | N/A | N/A | N/A | N/A |
| `POST /api/signup/*` | allowed (all 4) | allowed | allowed | token-scoped (OTP) | N/A | N/A | N/A | N/A | N/A |
| `GET /api/member/dashboard-summary` | 401 | allowed | 403 | N/A — service-scoped | N/A | N/A | N/A | N/A | N/A |
| `GET /api/member/subscriptions` | 401 | allowed | 403 | N/A — service-scoped | N/A | excluded | excluded | excluded | allowed (AcknowledgementOnly shown) |
| `GET /api/member/subscription-requests` | 401 | allowed | 403 | N/A — service-scoped | N/A | N/A | N/A | N/A | N/A |
| `GET /api/member/subscription-requests/{id}` | 401 | allowed | 403 | 404 | N/A | N/A | N/A | N/A | N/A |
| `POST /api/member/subscription-requests` | 401 | allowed | 403 | N/A — member ID from claims | N/A | N/A | N/A | N/A | N/A |
| `POST /api/member/subscription-requests/{id}/cancel` | 401 | allowed | 403 | 404 | N/A | N/A | N/A | N/A | N/A |
| `GET /api/company/dashboard-summary` | 401 | 403 | allowed | N/A — service-scoped | N/A | N/A | N/A | N/A | N/A |
| `GET /api/master/subscription-requests` | 401 | 403 | allowed | N/A — company-scoped | scoped to master's companies | N/A | N/A | N/A | N/A |
| `POST /api/master/subscription-requests/{id}/reject` | 401 | 403 | allowed | 404 | 404 (outside company) | N/A | N/A | N/A | N/A |
| `POST /api/master/subscription-requests/{id}/approve` | 401 | 403 | allowed | 404 | 404 | N/A | N/A | N/A | N/A |
| `GET /api/master/subscriptions` | 401 | 403 | allowed | N/A — CompanyMasterMemberId-scoped | N/A (filtered by CompanyMasterMemberId, not company) | N/A | N/A | N/A | N/A |
| `GET /api/master/subscriptions/{id}` | 401 | 403 | allowed | 404 | 404 | N/A | N/A | N/A | N/A |
| `POST /api/master/subscriptions/{id}/deactivate` | 401 | 403 | allowed | 404 | 404 | N/A | 409 NotActive | N/A | N/A |
| `GET /api/member/profile`, `GET /api/company/profile` | 401 | allowed | allowed | N/A — MemberId-scoped | N/A | N/A | N/A | N/A | N/A |
| `POST /api/member/profile/change-password` | 401 | allowed | allowed | N/A | N/A | N/A | N/A | N/A | N/A |
| `POST /api/member/profile/photo` | 401 | allowed | allowed | N/A | N/A | N/A | N/A | N/A | N/A |
| `GET /api/member/notifications` | 401 | allowed | allowed | N/A | N/A | N/A | N/A | N/A | N/A |
| `GET /api/cusdec/subscriptions` | 401 | allowed | allowed | N/A — MemberId-scoped | N/A | excluded | excluded | excluded | allowed (AcknowledgementOnly shown) |
| `GET /api/cusdec/{subId}` | 401 | allowed | allowed | 404 (NotOwner → NotFound) | 404 | 403 Expired | 403 Inactive | 403 KeyInvalid | allowed |
| `GET /api/cusdec/{subId}/cusdecs` | 401 | allowed | allowed | 404 | 404 | 403 Expired | 403 Inactive | 403 KeyInvalid | allowed |
| `POST /api/cusdec/{subId}/cusdecs/{id}/acknowledge` | 401 | allowed | allowed | 404 | 404 / CusDecNotFound | 403 | 403 | 403 | **allowed** (intended primary action) |
| `POST /api/cusdec/{subId}/cusdecs/{id}/disclaim` | 401 | allowed | allowed | 404 | 404 / CusDecNotFound | 403 | 403 | 403 | **allowed — not checked (API-3)** |
| `POST /api/cusdec/{subId}/cusdecs/{id}/complete` | 401 | allowed | allowed | 404 | 404 / CusDecNotFound | 403 | 403 | 403 | **allowed — not checked (API-3)** |
| `POST /api/cusdec/{subId}/cusdecs/{id}/reopen` | 401 | allowed | allowed | 404 | 404 / CusDecNotFound | 403 | 403 | 403 | **allowed — not checked (API-3)** |
| `GET /api/cusdec/{subId}/containers` | 401 | allowed | allowed | 404 | 404 | 403 | 403 | 403 | 403 AcknowledgementOnly |
| `GET /api/cusdec/{subId}/containers/{id}` | 401 | allowed | allowed | 404 | 404 | 403 | 403 | 403 | 403 AcknowledgementOnly |
| `GET /api/cusdec/{subId}/containers/{id}/status` | 401 | allowed | allowed | 404 | 404 | 403 | 403 | 403 | 403 AcknowledgementOnly |
| `POST /api/dev/subscriptions/rekey` | 401 | **allowed** (any auth'd user) | **allowed** (any auth'd user) | N/A | N/A | N/A | N/A | N/A | N/A |
| `GET /health` | **allowed** | allowed | allowed | N/A | N/A | N/A | N/A | N/A | N/A |

**Write endpoints where server does not enforce a rule the UI relies on:**

- `POST /api/cusdec/{subId}/cusdecs/{id}/disclaim` — UI hides "Disclaim" for AcknowledgementOnly plan holders (via `blocked` flag on strip endpoint), but the server allows it.
- `POST /api/cusdec/{subId}/cusdecs/{id}/complete` — same gap.
- `POST /api/cusdec/{subId}/cusdecs/{id}/reopen` — same gap.

---

## C. Cross-Cutting Security Checks

### C.1 — Login, Session Creation, Expiry, Logout, Cookie Flags

**Login:** Credentials validated via `IPasswordHasher.Verify` (PBKDF2-SHA1, 100k iterations). eReg validation for unactivated masters. CONFIRMED.

**Session creation:** `Guid.NewGuid()` used as session token (128-bit random). Written to `member_login_sessions` before cookie is issued. CONFIRMED.

**Session expiry:** Fixed 8-hour window from `LoginDateTime` checked in `SessionCookieAuthHandler.cs:41`: `session.LoginDateTime.AddHours(8) < DateTimeOffset.UtcNow`. No sliding expiry. No server-side absolute maximum beyond 8h. CONFIRMED.

**Cookie flags:** `HttpOnly=true`, `Secure=!isDevelopment`, `SameSite=Lax`, `Expires=+8h` (client-side expiry hint). The session row is the authoritative expiry; a client with a live cookie that has the correct session ID can still authenticate within 8h even if the cookie's client-side `Expires` has not been reached. CONFIRMED.

**Active-status re-check:** `SessionCookieAuthHandler.cs:48` — on every request, `UserStatusType != Active` causes authentication to fail, immediately blocking a deactivated account without requiring session revocation. CONFIRMED.

**Logout:** `AuthEndpoints.cs:63-80` — session row deleted, cookie deleted. CONFIRMED.

**Multi-session:** No limit on concurrent sessions. A user can log in from multiple devices simultaneously.

**Restart behaviour:** The lock (`IsWrongAttempt`, `LastLoginAttemptDateTime`) and the attempt counter (`PasswordAttemptsUsed`, `PasswordAttemptWindowStart`) are both on `member_users`, so a restart keeps them. An attempt that was being checked when the process stopped stays used until its window ends.

**Multi-instance behaviour:** Every instance uses the same counter on `member_users`. Reserving an attempt is one conditional UPDATE and PostgreSQL re-checks its conditions against the latest row, so parallel requests on any number of instances get at most 5 password checks per window. Covered by `LoginLockoutPostgresTests` (30 parallel requests, exactly 5 checks). The rate-limit counters are still per process; see D7 in `04-quality-production.md`.

---

### C.2 — CSRF Protection

**Cookie authentication:** Session cookie is `SameSite=Lax`. SameSite=Lax prevents the cookie from being sent on cross-site form `POST` requests (sub-resource requests) but does NOT protect against top-level navigations from other sites.

**No anti-CSRF token:** No `IAntiforgery` service, no `[ValidateAntiForgeryToken]`, no custom CSRF middleware. CONFIRMED by searching all files.

**CORS:** `AllowVite` policy allows only `http://localhost:5173` with `AllowCredentials()`. In production, no production origin is configured, so credentialed cross-origin requests from a production frontend URL would be blocked. CONFIRMED.

**Practical risk:** Because SameSite=Lax and CORS are both restricted, the CSRF risk for the production environment is low **if** the API and frontend are served same-origin (or the production CORS origin is never updated). However, if the production frontend is on a different origin and CORS is broadened to allow it, CSRF mitigation relies solely on SameSite=Lax. See **API-8**.

---

### C.3 — Rate Limiting

**Verdict:** No rate limiting configured. `AddRateLimiter` / `RequireRateLimiting` is not present in `Program.cs`. Confirmed by full-repo grep — only NuGet metadata references rate limiting, not application code. CONFIRMED.

**Impact:** See **API-7** (login brute-force partially mitigated by account lockout), **API-2** (OTP brute-force with no mitigation).

---

### C.4 — Lockout (Login)

**Mechanism:** Attempt counter and `IsWrongAttempt` flag on `member_users`. 5 attempts per 20-minute window, measured from the first attempt; the window does not slide. The fifth failure sets the lock, which expires after 20 minutes. A successful login, a password change, a verified reset code and a password reset clear the counter and the lock. If eReg is unavailable the attempt is given back; if the client disconnects it is not.

**Password change shares the lockout:** `ProfileService.ChangePasswordAsync` increments the same counter as `LoginService`. CONFIRMED.

**OTP verification does NOT share the lockout:** See **API-2**.

---

### C.5 — Password Hashing and Policy

**Algorithm:** PBKDF2-SHA1, 100,000 iterations, 34-byte salt, 64-byte key. Matches legacy `SimpleCrypto.NetCore` parameters.

**Policy:** Minimum 8, maximum 128 characters; requires uppercase, lowercase, digit, and special character. CONFIRMED at `PasswordPolicy.cs`.

**Constant-time comparison:** `CryptographicOperations.FixedTimeEquals` used in `Pbkdf2PasswordHasher.Verify`. CONFIRMED.

**Weakness:** SHA1 is deprecated for new PBKDF2 deployments. NIST SP 800-132 recommends SHA-256 or higher. At 100,000 iterations, offline cracking is slower than older parameters, but SHA1-based PBKDF2 is weaker than PBKDF2-SHA256 at equivalent iterations. See **API-11**.

---

### C.6 — Reset / OTP Generation, Expiry, Attempts, Reuse

**Password reset OTP:**
- Generated with `RandomNumberGenerator.GetInt32(100_000, 1_000_000)` — cryptographically random. CONFIRMED.
- Held only in memory: valid for 10 minutes, 5 wrong tries, single use (`OtpChallengeStore`). `ActivationCode` stays empty. Updated 24 Dec 2026; see **API-1** and **API-2** (resolved).
- OTP consumed on `ResetPasswordAsync`. Re-use prevented. CONFIRMED.
- Each new code replaces the previous one.

**Signup OTP:**
- Same generation mechanism. CONFIRMED.
- Same limits, also held only in memory. `OneTimePassword` stays empty. See **API-1** (resolved).
- Zeroed on `VerifyOtpAsync` success (marker technique). Cannot skip OTP step. CONFIRMED.
- **No attempt counter.** See **API-2**.

---

### C.7 — Signup and Account Enumeration

**`POST /api/signup/verify-tin`:** Returns distinct error codes per company state. An attacker can determine whether a TIN belongs to a registered company, an un-activated company, etc. This may be intentional (users need to know why their TIN is rejected) but is worth noting.

**`POST /api/signup/register`:** Returns `AccountExists` (409) if the email is already registered. Email enumeration via this endpoint is possible.

**`POST /api/auth/password-reset/forgot-password`:** Always returns `{sent:true}` (200). Enumeration prevented. CONFIRMED.

**`POST /api/auth/login`:** Unknown users, inactive accounts, wrong passwords and blank passwords all return the same `{code:"InvalidCredentials"}` 401. Unknown and inactive accounts run one dummy password hash, so the hashing time no longer gives them away. Remaining signals: a real account also does the attempt-counter and history writes, and a locked account returns `AccountLocked`, which shows that it exists (accepted). CONFIRMED.

---

### C.8 — Activation and the Fake eReg Guard Outside Development

**`FakeEregService`:** Runs in Development only (`EregSetup.cs`). It accepts only `Ereg:FakeValidPassword`; a missing or placeholder value is never accepted. Updated 24 Dec 2026, see **API-4**.

**`ClosedEregService`:** Runs outside Development when eReg is not configured. It throws `EregUnavailableException` (no login attempt used) and a warning is logged at startup. Updated 24 Dec 2026.

---

### C.9 — Dev-Only Endpoints

**`POST /api/dev/subscriptions/rekey`:** Registered only inside `if (app.Environment.IsDevelopment())` block (`Program.cs:124-137`). Not mapped in production. CONFIRMED.

**`app.MapOpenApi()`:** Also registered only in Development. CONFIRMED.

**Seed data:** Runs only in Development. CONFIRMED.

---

### C.10 — File Upload and Download

**Upload:** `POST /api/member/profile/photo`.
- **Size:** `[RequestSizeLimit(2_621_440)]` at the HTTP layer; 2 MB logical check in service. CONFIRMED.
- **Type:** Magic-byte detection (JPEG/PNG/WEBP only). MIME type from client is not trusted. CONFIRMED.
- **Path traversal:** `ResolveInside` checks for path separators and `..`, then verifies resolved path stays within the configured folder. CONFIRMED.
- **File naming:** `{memberId}_{32-hex-guid}.{ext}` — no user-controlled characters in the filename.
- **Storage location:** Configured via `Cdns:Storage:ProfileImagesPath`, resolved relative to content root (not web root). Files are not served by the web server directly. CONFIRMED.

**Download:** `GET /api/member/profile/photo`.
- Requires authentication (`MemberOrMaster` policy). CONFIRMED.
- `IsManaged(memberId, fileName)` enforces member-scoped filename pattern before reading. CONFIRMED.
- `X-Content-Type-Options: nosniff` returned. CONFIRMED.
- `Cache-Control: private, no-cache` returned. CONFIRMED.

**Who can read:** Any authenticated member can retrieve **their own** photo. No cross-user access. CONFIRMED.

---

### C.11 — Raw SQL and Injection

**`SignupService.GetTinStatusAsync` (`SignupService.cs:37`):**
```csharp
SqlQueryRaw<int>("SELECT check_tin_signup_status({0}) AS \"Value\"", tin)
```
Uses EF Core's parameterized `{0}` syntax — equivalent to a named parameter. No SQL injection. CONFIRMED.

**`AsycudaSyncService` (Oracle):** All parameters (`startDate`, `endDate`, `offset`, `pageSize`) added via `command.Parameters.Add(...)`. No string concatenation. CONFIRMED.

**All other DB access:** EF Core LINQ-to-SQL — parameterized by design. No `SqlQueryRaw` other than the one noted above.

---

### C.12 — HTML Rendering of Server Content

**Server responses:** All API endpoints return JSON (application/json). No server-side HTML rendering occurs. Frontend is a Vite SPA.

**Support content:** `SupportContentCache` loads JSON from local files. `renderAnswer.jsx` renders the Q&A tree on the client. No server-rendered HTML.

---

### C.13 — Global Exception Handling and 500 Responses

**Configuration:** No explicit `UseExceptionHandler` or custom `IExceptionHandler` registered in `Program.cs`. CONFIRMED by search.

**Default behaviour:** ASP.NET Core 10 `WebApplication` automatically enables `UseDeveloperExceptionPage()` in Development (by framework convention). In production, unhandled exceptions return 500 with an empty body or a standard problem-details response (depending on framework defaults). No stack traces are exposed in production.

**Unhandled exceptions reveal:** In Development, full stack trace and exception message. In production, only HTTP 500 status with minimal body. No custom `ProblemDetails` factory or error-enriching middleware is configured.

---

### C.14 — Null-Character and Oversized Input Handling

**Controllers:** `NullCharacterQueryStringFilter` registered globally for MVC controller actions (`Program.cs:46`). Rejects requests with `\0` in any query parameter name or value with 400. CONFIRMED.

**Minimal API endpoints:** `NullCharacterQueryStringFilter` is an `IActionFilter` and **does not apply to minimal API endpoints**. `AuthEndpoints.cs` and `DevSubscriptionEndpoints.cs` receive null characters in query parameters without rejection. See **API-6**.

**Body size:** Default ASP.NET Core request body size limit applies unless overridden. Photo upload controller uses `[RequestSizeLimit(2_621_440)]`. No global body size override found.

**Page-number overflow:** `Math.Max(1, page)` applied in all paginated services. `pageSize` clamped to [1, 100] (subscriptions, notifications) or [1, 50] (containers). Very large page numbers result in an empty page, not an error. Integer overflow: `(long)(page - 1) * pageSize >= total` check in `CusDecService.cs:167` uses `long` cast to prevent overflow. CONFIRMED.

---

### C.15 — CORS, HTTPS, Security Headers, Forwarded Headers

**CORS:** `AllowVite` policy hardcoded to `http://localhost:5173`, `AllowAnyHeader`, `AllowAnyMethod`, `AllowCredentials`. No production origin configured. See **API-8**. CONFIRMED.

**HTTPS redirect:** `UseHttpsRedirection` placed at `Program.cs:139` — after `MapControllers` (line 122) and after `MapAuthEndpoints` (line 142). See **API-10** / INV-1. CONFIRMED.

**HSTS:** `UseHsts()` not called. No `Strict-Transport-Security` header added. See **API-9**.

**Security response headers globally:** No global `X-Frame-Options`, `Content-Security-Policy`, `X-Content-Type-Options`, `Referrer-Policy`, or `Permissions-Policy` configured. `X-Content-Type-Options: nosniff` is set only on the photo download endpoint. See **API-9**.

**Forwarded headers:** `UseForwardedHeaders(fwdOptions)` with `XForwardedFor | XForwardedProto`. In Development, default loopback-only configuration is used. In non-Development, `KnownProxies` and `KnownNetworks` are cleared and re-populated from `Proxy:KnownProxies` / `Proxy:KnownNetworks` config. This is a secure configuration — no unlimited-proxy trust. CONFIRMED.

**AllowedHosts:** `"*"` in `appsettings.json`. Permits any `Host` header. See **API-15**.

**Cache headers:** Endpoints return no explicit `Cache-Control` headers except the photo endpoint. JSON API responses are not cached (default ASP.NET Core behaviour sets no cache headers for API responses, so proxies may cache GET responses without explicit `Cache-Control: no-cache`). See **API-9**.

---

### C.16 — Sensitive Data in Logs

**One-time codes:** Printed to the terminal in Development only, by `MailService`. Never logged elsewhere, and never saved to the database. See **API-5** (resolved).

**Tokens:** Signup tokens, activation tickets and session ids are never logged; signup lines name the `temporary_members` row number instead. The activation ticket travels in page state, not in the address, so web server logs do not get it. Updated 24 Dec 2026.

**Other sensitive fields:** Password hash/salt are never logged. Subscription HMAC key/secret logged at `SubscriptionAccessService.cs:107-108` (failure logs include `MemberSubscriptionId`, `CallerMemberId`, and access `Code` only — no key or secret). CONFIRMED.

**IP address:** `MemberLoginSessionIssuer.cs:62` logs the remote IP from `Connection.RemoteIpAddress`. When behind a forwarded-headers proxy, this correctly reflects the client IP. CONFIRMED.

---

---

## D. Findings

### API-1 — High — OTP has no time-based expiry — CONFIRMED — RESOLVED 11 Dec 2026

**Files:** `PasswordResetService.cs:27-46`, `SignupService.cs:143-203`

`LastOtpGeneratedDateTime` is stored in `MemberUser` and `CreatedDateTime` in `TemporaryMember` but neither is checked during OTP verification or password reset. An OTP issued by `forgot-password` remains valid indefinitely until used or overwritten by a new OTP request. A signup OTP remains valid until the `TemporaryMember` row is consumed.

```csharp
// PasswordResetService.cs:57-63 — no expiry check
var memberUser = await _db.MemberUsers
    .FirstOrDefaultAsync(u => u.UserName == userName, ct);
if (memberUser is null || !memberUser.IsActiveOtp || memberUser.ActivationCode != otpInt)
    return new VerifyOtpResult.Invalid();
// LastOtpGeneratedDateTime is set at line 39 but never checked here or in ResetPasswordAsync
```

**Recommendation:** Reject OTPs generated more than N minutes ago (e.g., 15 minutes). Check `LastOtpGeneratedDateTime` in both `VerifyOtpAsync` and `ResetPasswordAsync`.

**Resolved 11 Dec 2026:** codes moved to `OtpChallengeStore`: valid for 10 minutes, 5 wrong tries, single use. On 24 Dec 2026 the database copy was removed too.

---

### API-2 — High — No brute-force protection on OTP verification — CONFIRMED — RESOLVED 11 Dec 2026

**Files:** `PasswordResetService.cs:49-64`, `PasswordResetService.cs:66-101`, `SignupService.cs:172-204`

No attempt counter or lockout exists for OTP verification endpoints (`/password-reset/verify-otp`, `/password-reset/reset-password`, `/signup/verify-otp`). The OTP space is [100000, 999999] (900,000 values). An automated attacker can enumerate all values without being blocked.

The password reset `reset-password` endpoint is particularly exposed: it accepts both OTP and new password in a single call without any rate limiting or attempt counting. An attacker who knows a valid username can call this endpoint up to 900,000 times without any server-side block.

```csharp
// PasswordResetService.cs:66-80 — no attempt counter
public async Task<ResetPasswordResult> ResetPasswordAsync(
    string userName, string otp, string newPassword, CancellationToken ct = default)
{
    if (!OtpPolicy.IsValidFormat(otp) || !int.TryParse(otp, out var otpInt))
        return new ResetPasswordResult.InvalidOtp();
    var memberUser = await _db.MemberUsers
        .FirstOrDefaultAsync(u => u.UserName == userName, ct);
    if (memberUser is null) return new ResetPasswordResult.UserNotFound();
    if (!memberUser.IsActiveOtp || memberUser.ActivationCode != otpInt)
        return new ResetPasswordResult.InvalidOtp();
    // No attempt counter incremented here
```

**Recommendation:** Add an attempt counter (shared with or separate from the login lockout) on OTP verification. Lock out after 5–10 wrong OTP attempts. Add rate limiting on auth endpoints.

**Resolved 11 Dec 2026:** the fifth wrong try cancels the code (`OtpChallengeStore`), and these endpoints are rate limited.

---

### API-3 — High — AcknowledgementOnly plan restriction not server-enforced for CusDec write endpoints (disclaim, complete, reopen) — CONFIRMED

**Files:** `CusDecService.cs:255-343`, `CusDecSubscriptionScope.cs:43-58`, `ContainerService.cs:273-283`

The Container endpoints correctly gate `AcknowledgementOnly` subscriptions via `ResolveGatedAsync` (`ContainerService.cs:278-281`). The CusDec write endpoints (`DisclaimAsync`, `CompleteAsync`, `ReopenAsync`) use `ResolveSubscriptionAsync` which calls `SubscriptionAccessService.CheckAsync` — that check **does not include an AcknowledgementOnly gate**.

```csharp
// ContainerService.cs:278-281 — CORRECT (containers block AcknowledgementOnly)
if (result.Value!.SubscriptionActionTypeEnum == (int)SubscriptionActionTypeEnum.OnlyForAcknowledgement)
    return CusDecAccess<MemberSubscription>.Fail(SubscriptionAccessCode.AcknowledgementOnly);

// CusDecService.cs:258-260 — MISSING check for disclaim:
var access = await ResolveSubscriptionAsync(memberSubscriptionId, ct); // no AcknowledgementOnly gate
if (!access.IsOk) return CusDecActionResponse.Denied(access.Code);
```

A holder of an AcknowledgementOnly subscription can directly call `/api/cusdec/{subId}/cusdecs/{id}/disclaim`, `/complete`, and `/reopen` via the API, bypassing the UI restriction. The UI reliance on the `blocked` flag from the strip endpoint is not sufficient.

**Recommendation:** Add an AcknowledgementOnly check to `DisclaimAsync`, `CompleteAsync`, and `ReopenAsync`, or centralise it in `ResolveSubscriptionAsync` as an optional parameter.

---

### API-4 — High — `Ereg:UseFake=true` can be set in production, exposing a hardcoded bypass password — CONFIRMED — RESOLVED 24 Dec 2026

**Files:** `DependencyInjection.cs:53-55`, `FakeEregService.cs:14`

```csharp
// DependencyInjection.cs:53-55
var useFake = environment.IsDevelopment() || configuration.GetValue<bool>("Ereg:UseFake");
if (useFake)
    services.AddScoped<IEregService, FakeEregService>();
```

```csharp
// FakeEregService.cs:14
var validPassword = _config["Ereg:FakeValidPassword"] ?? "[removed]";
```

If `Ereg:UseFake=true` is set in a production environment, the eReg master activation check is bypassed. Any user who guesses or knows the fake password (`"[removed]"` from the source code, or whatever value is in `Ereg:FakeValidPassword`) can activate a master account. The default value is public (source code is in this repo).

**Recommendation:** Remove the `Ereg:UseFake` escape hatch from non-Development code, or add an explicit guard: `if (!environment.IsProduction()) { ... }`. The existing `ClosedEregService` (fail-closed) is the correct production default.

**Resolved 24 Dec 2026:** `Ereg:UseFake` and the hard-coded password were removed. Development runs `FakeEregService`; elsewhere the real `EregService` runs when `Ereg:ApiUrl` (https) and `Ereg:Secret` are set and are not placeholders, otherwise `ClosedEregService`, which answers "unavailable" (no login attempt used) with a startup warning. The rule is in `EregSetup.cs`. The old password is still in the git history, so it must not be used anywhere.

---

### API-5 — High — OTP logged in plaintext to application logs — CONFIRMED — RESOLVED 24 Dec 2026

**File:** `LoggingEmailService.cs:14`

```csharp
_logger.LogInformation("[EMAIL STUB] OTP {Otp} → {Email}", otp, toEmail);
```

The `LoggingEmailService` is the only registered `IEmailService`. Both the numeric OTP value and the target email address are written to `LogLevel.Information` logs. Any system or person with access to application logs can read all OTPs for all users. As this is the only delivery mechanism (no SMTP/SendGrid is wired), logs are also the only way OTPs reach users during development.

If logs are retained long-term, every OTP ever issued remains accessible. This makes the OTP mechanism ineffective as a security control in its current state.

**Recommendation:** Implement a real email delivery service (SMTP or SendGrid) before enabling OTP-based flows in any shared environment. If a log-based stub must remain, redact the OTP from the log message: log only that an OTP was sent, not its value.

**Resolved:** `MailService` replaced the stub on 11 Dec 2026. Since 24 Dec 2026 the code is printed in Development only, before the email is sent, whether SMTP is on, off or failing. No other environment ever logs it.

---

### API-6 — Medium — `NullCharacterQueryStringFilter` does not cover minimal API endpoints — CONFIRMED

**Files:** `NullCharacterQueryStringFilter.cs`, `Program.cs:46`, `AuthEndpoints.cs`, `DevSubscriptionEndpoints.cs`

```csharp
// Program.cs:45-46
builder.Services.AddControllers(options =>
    options.Filters.Add<NullCharacterQueryStringFilter>());
```

`IActionFilter` is an MVC pipeline concept. Minimal API endpoints added via `MapPost` / `MapGet` in `AuthEndpoints.cs` and `DevSubscriptionEndpoints.cs` bypass the filter pipeline. Query parameters to these endpoints are not checked for null characters.

The auth endpoints (`login`, `forgot-password`, etc.) receive `LoginRequest`, `ForgotPasswordHttpRequest`, etc. from JSON bodies, not query parameters, so the practical risk for the current auth endpoints is low. However, the filter's intent (global null-character rejection) is not fully realised. If new query-parameter-accepting minimal API endpoints are added, they will silently bypass the filter.

**Recommendation:** Extend null-character checking to minimal API endpoints, either via a custom `IEndpointFilter` registered on the auth group, or via middleware earlier in the pipeline.

---

### API-7 — Medium — No rate limiting on any endpoint — CONFIRMED

**Files:** `Program.cs` (full), DI configuration (full)

No `AddRateLimiter`, `RequireRateLimiting`, or any equivalent middleware is configured. Rate-limiting packages are available as transitive framework dependencies but are not activated.

The in-process login lockout provides partial protection for login attempts, but endpoints with no lockout (OTP verification, signup) and endpoints accessible anonymously (forgot-password) have no rate limit.

**Recommendation:** Add rate limiting on at minimum: `POST /api/auth/login` (supplement lockout), `POST /api/auth/password-reset/*` (OTP brute force), `POST /api/signup/*` (account creation spam).

---

### API-8 — Medium — CORS hardcoded to `http://localhost:5173`; no production origin configured — CONFIRMED

**File:** `Program.cs:22-31`

```csharp
policy.WithOrigins("http://localhost:5173")
      .AllowAnyHeader()
      .AllowAnyMethod()
      .AllowCredentials();
```

No second production origin is added. In a deployment where the frontend is served from a different origin than the API (e.g., `https://app.example.com` → `https://api.example.com`), all cross-origin API calls from the production frontend will be blocked. If CORS is later broadened to allow production origins, CSRF relies solely on `SameSite=Lax`.

**Recommendation:** Externalise the allowed origin to configuration (`Cors:AllowedOrigins` array) and load it in `Program.cs`. Document the production origin requirement.

---

### API-9 — Medium — No global HTTP security headers — CONFIRMED

**Files:** `Program.cs` (full — no `UseHsts`, no security header middleware)

The following headers are absent from all responses:
- `Strict-Transport-Security` (HSTS) — not applied, `UseHsts()` not called
- `X-Frame-Options` — absent (clickjacking risk for any browser that navigates to an API URL)
- `Content-Security-Policy` — absent
- `X-Content-Type-Options: nosniff` — present only on the photo endpoint (`MemberProfileController.cs:90`), not globally
- `Referrer-Policy` — absent
- `Permissions-Policy` — absent
- `Cache-Control: no-store` — absent on JSON API responses (GET responses could be cached by intermediate proxies)

**Recommendation:** Add a security-headers middleware (e.g., `app.Use(async (ctx, next) => { ctx.Response.Headers["X-Frame-Options"] = "DENY"; ... })` or use `NWebsec` / `Helmet`-equivalent). Add `UseHsts()` before `UseHttpsRedirection` in non-Development. Set `Cache-Control: no-store` on authenticated API responses.

---

### API-10 — Medium — `UseHttpsRedirection` placed after endpoint mappings — CONFIRMED

**File:** `Program.cs:139`

Reproduced from INV-1. `UseHttpsRedirection` is registered at line 139, after `MapControllers` (line 122), `MapHealthChecks` (line 141), and `MapAuthEndpoints` (line 142). In ASP.NET Core, terminal middleware and endpoint routing are already established before `UseHttpsRedirection` runs. Requests claimed by an endpoint do not pass through `UseHttpsRedirection`.

```csharp
app.MapControllers();         // line 122 — endpoints registered; terminal
...
app.UseHttpsRedirection();    // line 139 — too late
app.MapHealthChecks("/health"); // line 141
app.MapAuthEndpoints();       // line 142
```

**Recommendation:** Move `UseHttpsRedirection()` to before `UseRouting()` (line 118), or at minimum before `MapControllers()`.

---

### API-11 — Medium — PBKDF2 uses SHA1 (deprecated) — CONFIRMED

**File:** `Pbkdf2PasswordHasher.cs:16`

```csharp
var hash = Rfc2898DeriveBytes.Pbkdf2(plainPassword, salt, Iterations, HashAlgorithmName.SHA1, HashSize);
```

SHA1 is deprecated for new hashing applications. NIST SP 800-132 recommends SHA-256 or higher for PBKDF2 in new systems. The comment states this matches the legacy `SimpleCrypto.NetCore` parameters, suggesting backward compatibility with existing hashes is a constraint.

At 100,000 iterations, the practical cracking speed is significantly slower than a naive SHA1 hash, partially compensating. However, any new passwords hashed during the rewrite use SHA1, increasing the exposure window.

**Recommendation:** Plan a migration to PBKDF2-SHA256 (or Argon2id via `Microsoft.AspNetCore.Identity`'s hasher). On next login, re-hash with SHA-256 if the stored hash uses the old parameters (detectable by a version prefix). Existing hashes remain usable during the transition.

---

### API-12 — Low — Session cookie not `Secure` in Development — CONFIRMED

**File:** `MemberLoginSessionIssuer.cs:52`

```csharp
Secure = !_env.IsDevelopment(), // true in every env except Development
```

In Development, the `session_id` cookie is sent without the `Secure` flag, allowing it to be transmitted over HTTP. This is intentional for local development but means any Development environment accessible over a non-HTTPS network exposes sessions in transit.

**Recommendation:** Acceptable for local development. Ensure no Development-mode API is ever exposed to a non-loopback network interface without TLS.

---

### API-13 — Low — `/health` endpoint is unauthenticated and registered after endpoint mappings — CONFIRMED

**File:** `Program.cs:141`

`MapHealthChecks("/health")` is registered without `RequireAuthorization()`. No custom health checks are registered (only the default trivially-passing check). An unauthenticated caller can query application liveness. This is a low-risk information disclosure.

Additionally, `MapHealthChecks` is called after `app.UseHttpsRedirection()`, so the same HTTPS redirect gap applies.

---

### API-14 — Low — Dev `rekey` endpoint accessible to any authenticated user — CONFIRMED

**File:** `DevSubscriptionEndpoints.cs:15`

```csharp
var dev = app.MapGroup("/api/dev").RequireAuthorization();
```

`RequireAuthorization()` with no policy allows any authenticated user (Member or Master) to call `POST /api/dev/subscriptions/rekey`. Since this is Development-only, the practical risk is low, but a regular member could backfill subscription HMAC keys.

**Recommendation:** Add a `MasterOnly` policy requirement or a custom `DevAdminOnly` policy.

---

### API-15 — Low — `AllowedHosts: "*"` in `appsettings.json` — CONFIRMED

**File:** `backend/src/Cdns.Api/appsettings.json:7`

`AllowedHosts: "*"` disables ASP.NET Core's host header validation. Any `Host` header value is accepted. In a correctly configured reverse-proxy deployment, the proxy enforces the host, making this low risk. If the API is ever directly internet-exposed, this could enable host-header injection attacks.

**Recommendation:** Set `AllowedHosts` to the production domain(s) in production configuration.

---

### API-16 — Low — Reject/approve write endpoints have no explicit DB transaction — CONFIRMED

**Files:** `MasterSubscriptionRequestService.cs:113-150` (reject), `MasterSubscriptionService.cs:180-207` (deactivate)

`RejectRequestAsync` and `DeactivateAsync` perform multiple writes (status update + notification/history row) in a single `SaveChangesAsync` call. EF Core batches these in one network round-trip but does not explicitly open a transaction. If the DB enforces a constraint after the first write (unusual but possible), the row could be left in a partially updated state. The `ApproveRequestAsync` correctly wraps its writes in an explicit transaction.

**Recommendation:** Wrap multi-write operations in `BeginTransactionAsync` / `CommitAsync` for consistency, matching the pattern used in approve.

---

---

## Coverage Table

| File | Lines | Read | Reason if not full |
|------|-------|------|-------------------|
| `Cdns.Api/Program.cs` | 144 | Full | |
| `Cdns.Api/Controllers/SignupController.cs` | 78 | Full | |
| `Cdns.Api/Controllers/MemberController.cs` | 105 | Full | |
| `Cdns.Api/Controllers/MasterController.cs` | 174 | Full | |
| `Cdns.Api/Controllers/CompanyController.cs` | 27 | Full | |
| `Cdns.Api/Controllers/MemberProfileController.cs` | 106 | Full | |
| `Cdns.Api/Controllers/MemberNotificationsController.cs` | 33 | Full | |
| `Cdns.Api/Controllers/MemberSupportController.cs` | 35 | Full | |
| `Cdns.Api/Controllers/CusDecController.cs` | 144 | Full | |
| `Cdns.Api/Controllers/ContainerController.cs` | 80 | Full | |
| `Cdns.Api/Endpoints/Auth/AuthEndpoints.cs` | 163 | Full | |
| `Cdns.Api/Endpoints/Auth/AuthRequestModels.cs` | 17 | Full | |
| `Cdns.Api/Endpoints/Dev/DevSubscriptionEndpoints.cs` | 42 | Full | |
| `Cdns.Api/Endpoints/Subscriptions/SubscriptionAccessProblem.cs` | 52 | Full | |
| `Cdns.Api/Authentication/SessionCookieAuthHandler.cs` | 64 | Full | |
| `Cdns.Api/Authentication/CurrentUser.cs` | 59 | Full | |
| `Cdns.Api/Filters/NullCharacterQueryStringFilter.cs` | 50 | Full | |
| `Cdns.Api/appsettings.json` | 17 | Full | |
| `Cdns.Infrastructure/DependencyInjection.cs` | 88 | Full | |
| `Cdns.Infrastructure/Services/Auth/LoginService.cs` | 126 | Full | |
| `Cdns.Infrastructure/Services/Auth/MasterActivationService.cs` | 161 | Full | |
| `Cdns.Infrastructure/Services/Auth/PasswordResetService.cs` | 102 | Full | |
| `Cdns.Infrastructure/Services/Auth/MemberLoginSessionIssuer.cs` | 81 | Full | |
| `Cdns.Infrastructure/Services/Auth/AuthCacheKeys.cs` | 7 | Full | |
| `Cdns.Infrastructure/Services/SignupService.cs` | 268 | Full | |
| `Cdns.Infrastructure/Services/Profile/ProfileService.cs` | 240 | Full | |
| `Cdns.Infrastructure/Services/Profile/FileSystemProfileImageStorage.cs` | 74 | Full | |
| `Cdns.Infrastructure/Services/Profile/ImageSniffer.cs` | 39 | Full | |
| `Cdns.Infrastructure/Services/Subscriptions/SubscriptionAccessService.cs` | 109 | Full | |
| `Cdns.Infrastructure/Services/Subscriptions/MemberSubscriptionRequestService.cs` | 223 | Full | |
| `Cdns.Infrastructure/Services/Subscriptions/MasterSubscriptionRequestService.cs` | 453 | Full | |
| `Cdns.Infrastructure/Services/Subscriptions/MasterSubscriptionService.cs` | 232 | Full | |
| `Cdns.Infrastructure/Services/Subscriptions/MemberSubscriptionService.cs` | 48 | Full | |
| `Cdns.Infrastructure/Services/Subscriptions/MemberSubscriptionKeyService.cs` | 159 | Full | |
| `Cdns.Infrastructure/Services/Cusdec/CusDecService.cs` | 951 | Full | |
| `Cdns.Infrastructure/Services/Cusdec/CusDecSubscriptionScope.cs` | 113 | Full | |
| `Cdns.Infrastructure/Services/Cusdec/ContainerService.cs` | 325 | Full | |
| `Cdns.Infrastructure/Services/Notifications/NotificationService.cs` | 79 | Full | |
| `Cdns.Infrastructure/Services/Dashboard/MemberDashboardService.cs` | 99 | Full | |
| `Cdns.Infrastructure/Services/Dashboard/CompanyDashboardService.cs` | 119 | Full | |
| `Cdns.Infrastructure/Services/Dashboard/DashboardSupport.cs` | 88 | Full | |
| `Cdns.Infrastructure/Services/Support/SupportService.cs` | 19 | Full | |
| `Cdns.Infrastructure/Services/Support/SupportContentCache.cs` | 38 | Full | |
| `Cdns.Infrastructure/Security/Pbkdf2PasswordHasher.cs` | 27 | Full | |
| `Cdns.Infrastructure/ExternalServices/FakeEregService.cs` | 37 | Full | (contains both FakeEregService and ClosedEregService) |
| `Cdns.Infrastructure/ExternalServices/AsycudaSyncService.cs` | 200 | Full | |
| `Cdns.Infrastructure/Notifications/LoggingEmailService.cs` | 18 | Full | |
| `Cdns.Application/Security/PasswordPolicy.cs` | 18 | Full | |
| `Cdns.Application/Security/OtpPolicy.cs` | 12 | Full | |
| `Cdns.Application/Security/ProfileValidator.cs` | 68 | Full | |
| `Cdns.Infrastructure/Persistence/UtcDateTimeOffsetInterceptor.cs` | 44 | Not read | No security scope; UTC normalisation interceptor |
| `Cdns.Infrastructure/Persistence/UtcDateTimeOffsetCommandInterceptor.cs` | 77 | Not read | No security scope |
| `Cdns.Infrastructure/Sync/CusDecSyncProcessor.cs` | 116 | Not read | Background sync, no HTTP surface |
| `Cdns.Worker/Worker.cs` | 97 | Not read | Background worker, no HTTP surface |
| All entity files (48) | 987 total | Not read | No business logic |
| All EF config files (48) | 1,722 total | Not read | Schema definition only |
| All test files (21) | 8,260 total | Not read | Out of scope for this audit part |
| `appsettings.Development.json` | n/a | Not read | Audit rule 5 |

---

*End of 01-api-security.md. Branch `feature/QA-Testing`, commit `4792955f96869d055a762e0fca204c08071e4d40`.*
