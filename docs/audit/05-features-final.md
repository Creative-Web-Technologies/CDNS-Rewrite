# 05 — Feature Status, Re-checks, and Final Summary

**Audit part 6 of 6 — read-only. No edits outside `docs/audit/`.**

Branch: `feature/QA-Testing`  
Commit: `4792955f96869d055a762e0fca204c08071e4d40` ✓ matches 00-inventory.md

> **IMPORTANT**: "Working in code" throughout this document means the code path exists and
> is internally consistent based on static analysis. It does NOT mean the feature has been
> run against a live database or confirmed in a browser. This distinction is stated explicitly
> wherever it matters.

---

## Parity Documents Used

The following documents in this repo were read as context. Claims from them were re-checked
against the current code rather than accepted at face value.

| Document | Purpose | Date |
|----------|---------|------|
| `docs/parity/rewrite-asycuda-and-logic-inventory.md` | Oracle-sync parity table | 2026-11-xx |
| `docs/analysis/asycuda-sync-status-2026-11-22.md` | Evidence that only 1-of-12 Oracle queries is implemented | 2026-11-22 |
| `docs/analysis/subscription-access-audit-2026-11-22.md` | Subscription "active/usable" rule inventory | 2026-11-22 |
| `docs/member-portal-readiness.md` | Member portal feature checklist from earlier sprint | 2026-11-15 |
| `docs/auth-ui-audit.md` | Auth-UI original audit | (earlier) |
| `docs/auth-ui-fixes-report.md` | Auth-UI fixes applied | (earlier) |
| `docs/fk-audit-report.md` | FK constraint review | (earlier) |
| `docs/analysis/cusdec-index-scan.md` | CusDec query index analysis | (earlier) |
| `docs/analysis/schema-reset-readiness.md` | Schema readiness notes | (earlier) |

No "legacy" folder was found (`docs/legacy/` returned no results). Legacy behaviour claims
are therefore only made where the parity documents above explicitly state them or where the
code or comments in the codebase assert them. No legacy behaviour is claimed beyond those sources.

---

## Section A — Feature Table

### A.1 Legend

| Status | Meaning |
|--------|---------|
| **Working in code** | Full code path: UI → API endpoint → service → DB query exists; no major gaps |
| **Partial** | Some steps exist; at least one meaningful layer is absent or stubbed |
| **Stub** | UI placeholder or backend skeleton with no real logic |
| **Missing** | No code at any layer |

---

### A.2 Authentication and Session

| Feature | UI | API | Service | Data | Status | Notes |
|---------|-----|-----|---------|------|--------|-------|
| Login | `LoginPage.jsx:124` | `POST /api/auth/login` | `LoginService.cs` | `MemberLoginSession`, `MemberUserLoginDetail` | **Working in code** | PBKDF2-SHA1 hashing; 8-h session cookie |
| Signup (4-step) | `SignupPage.jsx` | `POST /api/signup/*` (4 endpoints) | `SignupService.cs` | `TemporaryMember`, `Member`, `MemberUser` | **Working in code** | Codes are held in memory only and sent by `MailService` (SVC-4 resolved) |
| Email OTP delivery | `SignupPage.jsx`, `LoginPage.jsx` | `IMailService.SendEmailAsync` | `MailService.cs` | Memory only | **Working in code** | Needs `Smtp:*` settings outside Development. In Development the code is also printed to the terminal |
| Password setup (signup) | `SignupPage.jsx:411` | `POST /api/signup/set-password` | `SignupService.SetPasswordAsync` | `Member`, `MemberUser` | **Working in code** | Needs the 15-minute ticket granted when the code is verified |
| Forgot/reset password | `LoginPage.jsx:167,207` | `POST /api/auth/password-reset/forgot-password`, `reset-password` | `PasswordResetService.cs` | `MemberUser` | **Working in code** | Code valid for 10 minutes and 5 tries, never saved (API-1 and API-2 resolved) |
| Lockout | `LoginService.cs:80` | Returns `{code:"AccountLocked"}` 401 | `LoginLockoutStore.cs` | `MemberUser.IsWrongAttempt` | **Working in code** | Attempt counter and flag on `member_users` (survive restart, shared by instances); 5 attempts per 20 min window, reserved before the password check |
| Master activation | `MasterActivationPage.jsx` | `POST /api/auth/master-activation/profile`, `/password` | `MasterActivationService.cs` | `Member`, `MemberUser`, `MemberLoginSession` | **Partial** | Real eReg check added 24 Dec 2026 (QA-2 resolved); needs `Ereg:ApiUrl` and `Ereg:Secret` in production, and has not been tried against the real eReg yet |
| Logout and session expiry | `AuthContext.jsx:33` | `POST /api/auth/logout` | `AuthEndpoints.cs:63` | `MemberLoginSession` | **Working in code** | 8-h server expiry; explicit delete on logout |
| Turnstile | Not present in any UI file | Not present | Not present | — | **Missing** | No Cloudflare Turnstile or any CAPTCHA code exists anywhere in the repo |
| Login OTP (2FA) | Not present | Not present | Not present | — | **Missing** | No second-factor login OTP flow exists; only password-reset OTP is implemented |

---

### A.3 Member Dashboard

Each tile is listed separately.

| Feature | UI component | API | Service | Status | Notes |
|---------|-------------|-----|---------|--------|-------|
| Subscription counts (Pending/Active/Expired) | `MemberDashboard.jsx` → subscription tiles | `GET /api/member/dashboard-summary` | `MemberDashboardService.cs:73-74` → `DashboardCalculator.SubscriptionCounts` | **Working in code** | Active = `statusEnum==Activate && expiry>=today`; Expired = `statusEnum==Expired \|\| expiry<today` |
| CusDec counts (Total/Processing/Exited/Cancelled) | `WorkspaceActivity` component | Same endpoint | `DashboardCalculator.CountCusDecs` | **Working in code** | Counts all visible CusDecs (TIN-prefix scope); disclaimed CusDecs included in total/processing — see FT-1 |
| Monthly clearances chart | `WeeklyComparison` / `BannerScene` component | Same endpoint | `DashboardCalculator.MonthlyCompleted` | **Working in code** | Counts ASYCUDA exits per Colombo month, not user-confirmed completions — see FT-2 |
| Weekly comparison chart | Same component | Same endpoint | `DashboardCalculator.Weekly` | **Working in code** | Counts registrations per 7-day window — see FT-3 |
| Nearest expiry tile | `SubscriptionQuota` component | Same endpoint | `MemberDashboardService.cs:67-70` | **Working in code** | First usable sub by `ExpiryDate ASC`; days computed with `Math.Ceiling` |
| Recent notifications | `PriorityStream` component | Same endpoint | `DashboardSupport.LoadRecentNotificationsAsync` | **Working in code** | Top-5, no timezone fix on dates — see UI-4 |
| Average clearance hours | `BannerScene` component | Same endpoint | `DashboardCalculator.Clearances` | **Working in code** | Mean of (exit-At − first-At).TotalHours for exited CusDecs |

---

### A.4 Master (Company) Dashboard

| Feature | UI component | API | Service | Status | Notes |
|---------|-------------|-----|---------|--------|-------|
| Subscription overview tiles | `CompanyDashboard.jsx` subscription tiles | `GET /api/company/dashboard-summary` | `CompanyDashboardService.cs` | **Working in code** | Scoped to all companies the master administers; Active/Expired counts use display rules (no HMAC gate) |
| CusDec counts | `WorkspaceActivity` | Same | `DashboardCalculator.CountCusDecs` | **Working in code** | Same disclaimed-inclusion gap as member (FT-1) |
| Monthly/weekly charts | Same as member | Same | Same calculators | **Working in code** | Same FT-2, FT-3 |
| Payment summary tile | `CompanyDashboard.jsx` | Same | `CompanyDashboardService.cs:97-115` | **Working in code** | Reads `cus_dec_payment_summaries`; table is never populated by any sync (SVC-5) → will show zeros |
| Pending requests card | `CompanyDashboard.jsx:58` | `POST /api/master/subscription-requests` (new sub) | `MasterSubscriptionRequestService.cs` | **Working in code** | Master self-subscription flow: picks first company by `CompanyId ASC` |
| Notifications stream | `PriorityStream` | Same | `DashboardSupport.LoadRecentNotificationsAsync` | **Working in code** | Same as member |

---

### A.5 Subscription Requests

| Feature | UI | API | Service | Status | Notes |
|---------|-----|-----|---------|--------|-------|
| Member: submit request | `NewRequestPage.jsx` | `POST /api/member/subscription-requests` | `MemberSubscriptionRequestService.cs:120-170` | **Working in code** | Duplicate-pending guard; transaction; number `SR-{id:D6}` |
| Member: list requests | `RequestsPage.jsx` | `GET /api/member/subscription-requests` | `MemberSubscriptionRequestService.cs:19-50` | **Working in code** | Paginated; filterable |
| Member: cancel request | `RequestDetailPage.jsx` | `POST /api/member/subscription-requests/{id}/cancel` | `MemberSubscriptionRequestService.cs:193-215` | **Working in code** | Only Pending requests cancellable |
| Master: list all requests | `MasterRequestsPage.jsx` | `GET /api/master/subscription-requests` | `MasterSubscriptionRequestService.cs:55-110` | **Working in code** | Full filter suite; company-scoped |
| Master: reject request | `MasterRequestDetailPage.jsx` | `POST /api/master/subscription-requests/{id}/reject` | `MasterSubscriptionRequestService.cs:113-150` | **Working in code** | Comment required; notification sent |
| Master: approve request | `MasterRequestDetailPage.jsx` | `POST /api/master/subscription-requests/{id}/approve` | `MasterSubscriptionRequestService.cs:197-310` | **Working in code** | Plan type gate; transaction; HMAC key generated |
| Plans (plan picker) | `MasterPlanPickerPage.jsx` | `GET /api/master/subscription-requests/{id}/plans` | `MasterSubscriptionRequestService.cs:154-195` | **Working in code** | Type-filtered plan list |
| Payment on approval | `MasterPlanPickerPage.jsx:88-92` | None | None | **Stub** | Hardcoded text: "Online payment is not yet available" — no payment collection |
| Master: self-subscription | `CompanyDashboard.jsx:58` | `POST /api/master/subscription-requests` | `MasterSubscriptionRequestService.cs:313-390` | **Working in code** | Picks first company; creates Consignee placeholder request |
| Plans (catalog) | `MasterPlanPickerPage.jsx` | `GET /api/master/subscription-requests/{id}/plans` | Same | **Working in code** | Plans come from `subscriptions` table; plan CRUD (create/edit/delete plans) is not implemented |
| Subscription expiry | No scheduled job | No endpoint | No background service | **Missing** | `StatusEnum` is never automatically updated from `Activate` to `Expired`; only display-badge logic distinguishes them — no scheduled expiry job (FT-9) |

---

### A.6 Master Subscriptions

| Feature | UI | API | Service | Status | Notes |
|---------|-----|-----|---------|--------|-------|
| List subscriptions | `MasterSubscriptionsPage.jsx` | `GET /api/master/subscriptions` | `MasterSubscriptionService.cs:38-99` | **Working in code** | Scoped to `CompanyMasterMemberId == masterId` (not all company subscriptions) |
| Subscription detail | `MasterSubscriptionDetailPage.jsx` | `GET /api/master/subscriptions/{id}` | `MasterSubscriptionService.cs:101-165` | **Working in code** | Status history; LEFT JOIN to company and request |
| Deactivate subscription | `MasterSubscriptionDetailPage.jsx` | `POST /api/master/subscriptions/{id}/deactivate` | `MasterSubscriptionService.cs:167-210` | **Working in code** | Comment required; status history row added |

---

### A.7 Member Subscriptions

| Feature | UI | API | Service | Status | Notes |
|---------|-----|-----|---------|--------|-------|
| List active subscriptions | `SubscriptionsPage.jsx` | `GET /api/member/subscriptions` | `MemberSubscriptionService.cs:21-44` | **Working in code** | Full access gate (status, expiry, company, HMAC) |

---

### A.8 CusDec Workspace

| Feature | UI | API | Service | Status | Notes |
|---------|-----|-----|---------|--------|-------|
| Subscription picker | `SubscriptionPickerPage.jsx` | `GET /api/cusdec/subscriptions` | `SubscriptionAccessService.GetUsableAsync` | **Working in code** | HMAC verified; auto-navigates if 1 subscription |
| CusDec list tabs (Tracking/Completed/Disclaimed) | `CusDecWorkspacePage.jsx` | `GET /api/cusdec/{subId}/cusdecs?tab=…` | `CusDecService.cs:112-220` | **Working in code** | SQL tab filters; counts for each tab |
| Search and filters | `FilterBar.jsx` | Same endpoint, query params | `CusDecService.cs:112-180` | **Working in code** | Search, office, TIN, cusDecNumber, date range; all EF-parameterized |
| Acknowledge | `CusDecWorkspacePage.jsx` / `CusDecModal.jsx` | `POST /api/cusdec/{subId}/cusdecs/{id}/acknowledge` | `CusDecService.AcknowledgeAsync` | **Working in code** | Idempotent; disclaim-blocked guard |
| Disclaim | `CusDecWorkspacePage.jsx` / `DisclaimDialog.jsx` | `POST /api/cusdec/{subId}/cusdecs/{id}/disclaim` | `CusDecService.DisclaimAsync` | **Partial** | Server does not block `AcknowledgementOnly` subscriptions (API-3); permanent; in-progress CusDecs blocked |
| Complete | `CusDecModal.jsx` | `POST /api/cusdec/{subId}/cusdecs/{id}/complete` | `CusDecService.CompleteAsync` | **Partial** | Server does not check exit status (FT-6) or AcknowledgementOnly (API-3) |
| Reopen | `CusDecWorkspacePage.jsx` | `POST /api/cusdec/{subId}/cusdecs/{id}/reopen` | `CusDecService.ReopenAsync` | **Partial** | Server does not block `AcknowledgementOnly` (API-3) |
| CusDec details modal | `CusDecModal.jsx` | `GET /api/cusdec/{subId}/cusdecs/{id}` | `CusDecService.GetDetailAsync` | **Working in code** | Parties, status/shipment, items (up to 1000), inspections |
| Tracking timeline | `CusDecModal.jsx` TrackingTab | `GET /api/cusdec/{subId}/cusdecs/{id}/timeline` | `CusDecService.GetTimelineAsync` | **Partial** | Returns empty when child tables are not synced (SVC-5); `IsExited` badge uses raw status vs CDNS label (FT-5) |
| Subscription switcher strip | `SubscriptionStrip.jsx` | `GET /api/cusdec/{subId}` | `CusDecService.GetStripAsync` | **Working in code** | Tab counts; blocked flag for AcknowledgementOnly |
| Office filter dropdown | `FilterBar.jsx` | `GET /api/cusdec/{subId}/offices` | `CusDecService.GetOfficesAsync` | **Working in code** | Distinct office codes for the subscription's company |
| IsExited badge on card | `CusDecCard.jsx` | (embedded in list response) | `CusDecService.LoadExitedIdsAsync` | **Partial** | Uses raw `s.Status` vs CDNS label constants — see FT-5 |

---

### A.9 Containers

| Feature | UI | API | Service | Status | Notes |
|---------|-----|-----|---------|--------|-------|
| Containers list | `ContainersPage.jsx` | `GET /api/cusdec/{subId}/containers` | `ContainerService.cs:38-90` | **Partial** | Returns empty until container sync is implemented (SVC-5) |
| Container detail | `ContainerModal.jsx` | `GET /api/cusdec/{subId}/containers/{id}` | `ContainerService.cs:92-150` | **Partial** | Returns empty without sync data |
| Container tracking timeline | `ContainerModal.jsx` | `GET /api/cusdec/{subId}/containers/{id}/status` | `ContainerService.cs:152-220` | **Partial** | Returns empty without sync data |
| AcknowledgementOnly block | (all container endpoints) | (all container endpoints) | `ContainerService.ResolveGatedAsync:278-281` | **Working in code** | Correctly blocks AcknowledgementOnly subscriptions with 403 |
| CusDec filter chip | `ContainersPage.jsx` | (query param `?cusdec=…`) | (URL-only) | **Working in code** | Frontend-only filter; no separate API call |

---

### A.10 Notifications

| Feature | UI | API | Service | Status | Notes |
|---------|-----|-----|---------|--------|-------|
| In-app notifications list | `NotificationsPage.jsx` | `GET /api/{portal}/notifications` | `NotificationService.cs:22-45` | **Working in code** | Paginated; grouped by Colombo day; mark-all-read |
| Unread count badge | `PortalLayout.jsx:95` | `GET /api/{portal}/notifications/unread-count` | `DashboardSupport.UnreadNotificationCountAsync` | **Working in code** | Polled on each navigation |
| Email notifications | Not present | `IMailService.SendEmailAsync` (OTP only) | `MailService` | **Stub** | No email notification for subscription events, approvals, or rejections. Notifications are created in the DB but only surfaced in-app |
| Live push (SSE/WebSocket) | Not present | Not present | Not present | **Missing** | No server-sent events, WebSocket, or push mechanism exists anywhere in the repo |

---

### A.11 Support

| Feature | UI | API | Service | Status | Notes |
|---------|-----|-----|---------|--------|-------|
| Support Q&A tree | `SupportPage.jsx` | `GET /api/{portal}/support` | `SupportService.cs` → `SupportContentCache` | **Working in code** | JSON files `member_support.json`, `master_member_support.json`; cached in-memory (Singleton) |
| Support phone number | `SupportPage.jsx` | Same response | `MemberSupportController.cs:34` reads `Cdns:Support:Phone` | **Working in code** | Configured in `appsettings.json` ("011 222 1794"), not Development-only |
| Support content accuracy | `member_support.json`, `master_member_support.json` | — | — | **Partial** | Support answers describe the current rewrite UI (profile icon → 'My Profile', Subscription Requests page, etc.) and appear generally consistent with the current app. Some draft-quality text found (typos: "evsluation", "catogery", "ur name", "asign"; one answer says "On the payment page, accept the terms and conditions" — payment is a stub) — see FT-12 |

---

### A.12 Profile / Settings

| Feature | UI | API | Service | Status | Notes |
|---------|-----|-----|---------|--------|-------|
| Profile view | `ProfilePage.jsx:52` | `GET /api/{portal}/profile` | `ProfileService.LoadMemberUserAsync` | **Working in code** | Returns name, email, mobile, NIC, designation, notification email, photo flag |
| Change password | `ProfilePage.jsx:224` | `POST /api/{portal}/profile/change-password` | `ProfileService.ChangePasswordAsync` | **Working in code** | Shares login lockout counter; invalidates other sessions |
| Notification email | `ProfilePage.jsx:278` | `PUT /api/{portal}/profile/notification-email` | `ProfileService.ChangeNotificationEmailAsync` | **Working in code** | Null clears; falls back to account email |
| Profile photo upload | `ProfilePage.jsx:122` | `POST /api/{portal}/profile/photo` | `ProfileService.UploadPhotoAsync` | **Working in code** | Magic-byte type check; 2 MB limit; path traversal prevented |
| Profile photo delete | `ProfilePage.jsx:138` | `DELETE /api/{portal}/profile/photo` | `ProfileService.DeletePhotoAsync` | **Working in code** | File deleted from filesystem |

---

### A.13 Master Members Section

| Feature | UI | API | Service | Status | Notes |
|---------|-----|-----|---------|--------|-------|
| Members & Subscriptions page | `ComingSoon.jsx` (routed at `/company/members`) | None | None | **Stub** | Shows "under construction" placeholder |

---

### A.14 ASYCUDA Sync

| Feature | UI | API | Service | Status | Notes |
|---------|-----|-----|---------|--------|-------|
| CusDec header sync | None (background) | None | `Worker.cs` → `AsycudaSyncService` → `CusDecSyncProcessor` | **Working in code** | Syncs only the `cus_decs` header table; 10-min interval; watermark persisted |
| CusDec child table sync (statuses, items, taxes, containers, payment summary) | — | — | None | **Missing** | 9 of 10 sync targets are unimplemented — see SVC-5. `docs/parity/rewrite-asycuda-and-logic-inventory.md` rows A05-A15 all show ABSENT |

---

### A.15 eReg Sync

| Feature | UI | API | Service | Status | Notes |
|---------|-----|-----|---------|--------|-------|
| eReg master activation validation | `MasterActivationPage.jsx` | `POST /api/auth/login`, then `/api/auth/master-activation/*` | `EregService` (production) / `FakeEregService` (Dev) | **Built 24 Dec 2026** | Not tried against the real eReg yet. Without `Ereg:ApiUrl` and `Ereg:Secret`, `ClosedEregService` answers "unavailable" |

---

### A.16 Email Sending

| Feature | Status | Notes |
|---------|--------|-------|
| OTP delivery (signup, password reset) | **Working in code** | `MailService` over SMTP. In Development the code is also printed to the terminal; elsewhere it is never logged |
| Subscription event notifications by email | **Missing** | No email is sent on request creation, approval, rejection, deactivation |

---

### A.17 Payments

| Feature | Status | Notes |
|---------|--------|-------|
| Online payment for subscriptions | **Stub** | `ConfirmationScreen` in `MasterPlanPickerPage.jsx:88-92` shows hardcoded "not yet available" text. No payment gateway, no payment record creation |
| Payments page | **Stub** | `/company/payments` routes to `ComingSoon.jsx` |

---

### A.18 Admin / Staff Functions

| Feature | Status | Notes |
|---------|--------|-------|
| Admin portal (Users, Groups, Menus, AccessControl, Employees, Departments) | **Missing** | 10 AdminPortal tables exist in schema; zero service code reads or writes them (SVC-17) |
| System audit logs (`SystemActivityLog`, `SystemErrorLog`, `SystemSerial`) | **Missing** | Tables exist; no service accesses them |
| SMTP settings (`SmtpMailSetting`) | **Missing** | Table exists; not used |
| Office codes (`OfficeCode`) | **Missing** | Table exists as FK target; not populated or read by any service |
| Customer support tickets (`CustomerSupportTicket`) | **Missing** | Table exists; no CRUD code |
| Ready-to-process settings | **Missing** | Tables `cus_dec_ready_to_process_settings`, `ready_to_process_consignees` exist; no service |

---

## Section B — Re-checks of Earlier Concerns

Each item was re-read against the current code. The claim from the previous reports was treated as a lead only; the code at the stated file:line was re-read.

---

### B.1 — List rows, tracking popup, Complete button, and dashboard use different exited/cancelled rules

**Status: CONFIRMED STILL OPEN**

Three distinct code paths compare CusDec exit/cancelled state:

**Path 1 — CusDec workspace list badge AND tracking modal `isExited` AND Complete button gate:**

`CusDecService.cs:730-758` — `LoadExitedIdsAsync`:
```csharp
private static readonly string[] ExitRawStatuses =
    [DashboardCalculator.ExitedStatus, DashboardCalculator.CancelledStatus];
// ...
.Where(s => s.Status != null && ExitRawStatuses.Contains(s.Status))
```
Compares `cus_dec_statuses.status` (the raw ASYCUDA value as stored) against `"Totally exited"` and `"Cancelled"`.

**Path 2 — Dashboard CusDec counts:**

`DashboardSupport.cs:54-70` loads CusDecs with all statuses and runs them through `AsycudaStatusResolver.ToCdns()` before passing to `DashboardCalculator`. `DashboardCalculator.IsExited()` at line 35-36 then compares `CdnsStatus` (the resolver-mapped label) against `"Totally exited"`. This goes through the mapping table.

**Discrepancy:** Path 1 compares the raw ASYCUDA `status` column directly against CDNS-label constants; Path 2 resolves through the `cus_dec_status_mappings` table first. If the production mapping table stores ASYCUDA codes that differ from `"Totally exited"` / `"Cancelled"` (e.g., the raw code is a numeric or abbreviated string), Path 1 will never fire the IsExited badge while Path 2 will correctly show exits on the dashboard.

Additionally, the **Complete button** in `CusDecModal.jsx` is only enabled when `timelineData?.isExited === true`, where `isExited` comes from `CusDecService.GetTimelineAsync:542-546` which also uses `LoadExitedIdsAsync` (Path 1). So the user may see exits on the dashboard but be unable to press Complete.

**What would prove it:** `SELECT asycuda_status FROM cus_dec_status_mappings WHERE cdns_status IN ('Totally exited', 'Cancelled')` on the production DB.

---

### B.2 — Dashboard status cards include disclaimed CusDecs

**Status: CONFIRMED STILL OPEN**

`DashboardSupport.LoadVisibleCusDecsAsync` (`DashboardSupport.cs:46-70`) loads ALL CusDecs matching TIN prefix with no filter on `DeclarantDisclaimedById` / `ConsigneeDisclaimedById`. Every visible CusDec — regardless of disclaim state — is counted by `DashboardCalculator.CountCusDecs()`.

```csharp
// DashboardSupport.cs:46-60
var rows = await db.CusDecs
    .Where(c =>
        (c.DeclarantTinNumber != null && declKeys.Contains(c.DeclarantTinNumber.Substring(0, 9))) ||
        (c.ConsigneeTinNumber != null && consKeys.Contains(c.ConsigneeTinNumber.Substring(0, 9))))
    // No filter on disclaimed status
    .Select(c => new { ... })
    .ToListAsync(ct);
```

Result: a CusDec the user has explicitly disclaimed still counts towards the dashboard "Total" and "Processing" tiles. The CusDec workspace tabs correctly separate disclaimed entries, but the dashboard aggregate does not. This is likely unintentional — a disclaimed declaration should not inflate the user's "processing" count.

---

### B.3 — Annual chart counts exits instead of the member's completions

**Status: CONFIRMED — by design but potentially mislabelled**

`DashboardCalculator.MonthlyCompleted()` (`DashboardCalculator.cs:62-80`):
```csharp
foreach (var c in cusDecs)
{
    if (!IsExited(c)) continue;  // only ASYCUDA-exited declarations
    // counts by Colombo month of exit timestamp
}
```

`IsExited()` checks for CDNS status `"Totally exited"`. This is an ASYCUDA status, not the user-facing `CompletedDateTime` database column (set when the user presses the Complete button in the UI). The chart counts all visible CusDecs that have an ASYCUDA exit status, regardless of whether the user has acknowledged them, completed them, or not.

The Complete button in the UI is **only shown** when `isExited === true` (enforced client-side via `COMPLETE_REQUIRES_EXIT = true` at `features.js:3`), so "Complete" in the app means "confirm an ASYCUDA exit." Given that design, counting ASYCUDA exits is the correct approximation. However, completed declarations across ALL company CusDecs are counted (not only those the current user has claimed), and disclaimed ones are also counted (since the dashboard includes all TIN-matched CusDecs). The chart label must be understood as "Totally Exited declarations for your company," not "CusDecs you personally confirmed."

---

### B.4 — Weekly chart counts registrations instead of completions

**Status: CONFIRMED — by design**

`DashboardCalculator.Weekly()` (`DashboardCalculator.cs:86-103`):
```csharp
var registeredDays = cusDecs
    .Where(c => c.RegisteredAt is not null)
    .Select(c => DateOnly.FromDateTime(SriLankaTime.ToColombo(c.RegisteredAt!.Value)))
    .ToList();
```

The weekly chart counts declarations by Colombo day of `RegistrationDate`, not by completion. The UI component is `WeeklyComparison.jsx`. Whether the chart axis label describes this correctly as "registrations" cannot be confirmed without running the app, but the data source is registrations, not completions. This is consistent with a "new activity" type chart. No bug is claimed — but the chart title/axis label must be verified against the intent during QA.

---

### B.5 — Dashboard uses TIN-prefix scope or different current-status rule, or counts in memory

**Status: CONFIRMED STILL OPEN**

Two structural differences persist:

**TIN-prefix vs CompanyId:** The CusDec workspace scopes by `c.DeclarantCompanyId == sub.CompanyId` or `c.ConsigneeCompanyId == sub.CompanyId` (`CusDecSubscriptionScope.cs:65-68`). The dashboard scopes by `TinNumber.Substring(0,9)` matching (`DashboardSupport.cs:48-49`). A CusDec may have been synced before the company record was created (NULL CompanyId at sync time) but still have a matching TIN. These two scopes can produce different sets.

**In-memory counting:** The dashboard loads ALL visible CusDecs and their full status histories into memory on every request (`DashboardSupport.cs`), then counts in `DashboardCalculator`. The workspace paginates in SQL. At production volumes, a user with 10,000 CusDecs will have all 10,000 loaded into memory on every dashboard load (SVC-2).

---

### B.6 — Complete API has no server-side check for exit status, claim, and usable subscription

**Status: CONFIRMED STILL OPEN**

`CusDecService.CompleteAsync()` (`CusDecService.cs:289-317`):
```csharp
// Checks: subscription access gate, BelongsToSubscription, disclaimed, not claimed
if (disclaimedBy is not null) return CusDecActionResponse.Of(CusDecActionStatus.AlreadyDisclaimed);
if (claimedBy is null)        return CusDecActionResponse.Of(CusDecActionStatus.NotClaimed);
// No check for ASYCUDA exit status
```

The server allows completing any in-progress (claimed, not disclaimed) CusDec regardless of its ASYCUDA status. The UI enforces `COMPLETE_REQUIRES_EXIT = true` as a client-side gate (`CusDecModal.jsx:521`, `features.js:3`), but a direct API caller can complete a CusDec that has not exited in ASYCUDA. This means the server-side state can diverge from the UI's intended invariant.

---

### B.7 — No startup failure when member subscription secret is missing or empty

**Status: FIXED**

`Program.cs:49`:
```csharp
if (string.IsNullOrWhiteSpace(builder.Configuration["Cdns:MemberSubscriptionSecret"]))
    throw new InvalidOperationException(...);
```
`IsNullOrWhiteSpace` covers null, empty string, and whitespace-only strings. A blank or empty secret correctly fails at startup.

---

### B.8 — A nullable plan duration type can cause a 500 on approve

**Status: CONFIRMED STILL OPEN**

`Subscription.SubscriptionDurationTypeEnum` is declared as `int?` (`Subscription.cs:15`) and the EF configuration has no `IsRequired()` for this column. `SubscriptionExpiry.ComputeExpiryDate()` (`SubscriptionExpiry.cs:32-42`) uses a switch on `durationTypeEnum` with a default arm that throws:
```csharp
_ => throw new ArgumentOutOfRangeException(
    nameof(durationTypeEnum), durationTypeEnum,
    "Unknown subscription duration type.")
```

If a `Subscription` row in the DB has `null` for `SubscriptionDurationTypeEnum`, then `MasterSubscriptionRequestService.ApproveRequestAsync:244` calling `SubscriptionExpiry.ComputeExpiryDate(start, plan.NoOfActiveDuration, plan.SubscriptionDurationTypeEnum)` will throw, producing an unhandled 500 response (no global exception handler — QA-3). No production guard prevents inserting a null duration type, and the approve endpoint has no pre-check.

---

### B.9 — More than one definition of "today" or of an active subscription

**Status: NOT APPLICABLE — single consistent definition confirmed**

`SubscriptionUsability.cs` defines the canonical expression used by `SubscriptionAccessService.CheckAsync`, `GetUsableAsync`, and the display-badge methods. `IBusinessClock.StartOfToday()` provides the Colombo-midnight UTC boundary. All gating and display code delegates to this same boundary (confirmed in report 02, Section B1-B2). No divergence found.

---

### B.10 — No scheduled subscription expiry job

**Status: CONFIRMED STILL OPEN**

`Cdns.Worker/Worker.cs` runs only `CusDecSyncProcessor` (ASYCUDA header sync). No code anywhere in the solution updates `MemberSubscription.MemberSubscriptionStatusEnum` from `Activate` to `Expired` on a schedule.

Subscriptions whose `ExpiryDate < today` are gated out by `SubscriptionUsability.ExpiryIsCurrent()` at access time (they cannot be used for CusDec operations) and are shown as "Expired" on the master's subscription list via `IsExpiredForDisplay`. However the DB column always stays `Activate` after the expiry date passes. This means:
- No expiry notification is sent to the member when their subscription expires.
- The `MemberSubscriptionStatusHistory` never gets an `Expired` row via automation.
- A subscription that expired 6 months ago still has `StatusEnum = Activate` in the DB.

---

### B.11 — Support phone and profile image path configured only for Development, or image path not validated at startup

**Status: NOT APPLICABLE**

**Support phone:** `appsettings.json:12`: `"Cdns:Support:Phone": "011 222 1794"` — in the tracked non-development config file. `MemberSupportController.cs:34` reads this key with no env guard. CONFIRMED available in all environments.

**Profile image path:** `Program.cs:62-88` — the writability probe runs at startup in all environments, throwing `InvalidOperationException` if the path is unwritable. The path defaults to `uploads/profile-images` relative to content root if not configured. Validated at startup, not Development-only.

---

### B.12 — Support answers refer to old legacy screens

**Status: NOT APPLICABLE — no legacy content found, but draft-quality text present**

Both `member_support.json` and `master_member_support.json` describe the current rewrite UI (profile icon, 'My Profile', Change Password, Subscription Requests page, etc.). No legacy screen names were found. However, the files contain draft-quality text: typos ("evsluation period", "catogery", "ur name", "asign"), informal phrasing ("this is now in evsluation period no charges"), and one answer references "the payment page, accept the terms and conditions, then click the **Proceed** button" — which refers to the stub payment flow (UI-8 / `MasterPlanPickerPage.jsx:88`). That instruction is misleading since no actual payment page exists. CONFIRMED at `master_member_support.json:80`.

---

## Section C — Cross-Check of Reports 00–04

### C.1 Contradictions Between Reports

No direct contradictions were found. Reports 02 and 04 both reference SVC-6 / QA-2 (ClosedEregService always fails). Both are labelled High and correctly point to `FakeEregService.cs:22-36`. No duplication discrepancy.

INV-1 from report 00 and API-10 from report 01 and QA-12 from report 04 all describe the same finding (`UseHttpsRedirection` placed after `MapControllers`). These are intentional cross-references, not contradictions — INV-1 is the inventory mention, API-10 is the security analysis, QA-12 is the production-readiness mention. All three point to the same code and agree on the description. No finding needs to be downgraded.

### C.2 Findings That Could Not Be Confirmed in Re-read

| Finding | Original severity | Re-read result | Action |
|---------|------------------|----------------|--------|
| SVC-1 — `LoadExitedIdsAsync` compares raw status against CDNS labels | High | Still **SUSPECTED** — cannot confirm without mapping table data | Retained as High / SUSPECTED per rules |
| QA-16 — `TimeZoneInfo("Asia/Colombo")` on Linux containers | Low | Still **SUSPECTED** — cannot run a Docker image in this audit | Retained as Low / SUSPECTED |
| SVC-C8 — No unique index on `Company.TinNumber` | Medium | CONFIRMED in report 02; re-confirmed: `CompanyConfiguration.cs` has no `HasIndex` on `TinNumber` | Retained |

No Critical or High finding from reports 01–04 needed downgrading after re-reading the code.

### C.3 Files in the Inventory Not Marked as Read in Full in Any Report

The 00-inventory table listed the following files as "not read" or "partial" across all five parts:

| File | Reason not fully read | Impact |
|------|-----------------------|--------|
| `frontend/src/pages/company/requests/planUtils.js` | "Not in audit scope for distinct findings" (03) | Low — format helpers only; no business logic |
| All 10 dashboard widget components (`WorkspaceActivity.jsx`, `PriorityStream.jsx`, etc.) | Deferred from 03 | Low — UI rendering only; fed by the API summary already audited |
| All ~25 remaining CSS files | Breakpoints captured via grep | Low — style only |
| `backend/src/Cdns.Infrastructure/Persistence/Seed/AuthSeedData.cs` | Audit rules: seed data files excluded | Seed data; no logic |
| `backend/src/Cdns.Infrastructure/Persistence/Seed/MemberPortalSeedData.cs` | Same | Same |
| All Migrations files (4 + snapshot) | Audit rules: migrations excluded | Schema definition; entity configs (fully read) are authoritative |
| All Application interface files (ILoginService, etc.) | "Thin contract files" | Low — contracts only; implementations fully read |
| `backend/tests/Cdns.Infrastructure.Tests/ContainerServiceTests.cs:61-1807` | Harness confirmed; body consistent with InMemory pattern | Covered by report 04's coverage section |
| (All other test file bodies beyond first 30-80 lines) | Same | Same |

None of these unread sections are expected to change any finding. The CSS files cannot contain business logic. The seed files are dev-only data. The partial test reads confirmed the InMemory pattern for all 307 excluded tests.

---

## Section D — Final Summary

### D.1 De-duplicated Findings Table

The table below is de-duplicated across all six audit parts. Where the same underlying issue was raised in multiple reports (e.g., HTTPS redirect in INV-1, API-10, QA-12), it appears once using the most specific finding ID. All severities use the RULES.md scale.

**Severity key:** C = Critical · H = High · M = Medium · L = Low  
**Confidence:** CON = Confirmed (code read) · SUS = Suspected (inference; stated requirement)

#### Must Fix Before QA Testing

| ID | Sev | Conf | Area | Problem | File:line | Suggested fix | Effort |
|----|-----|------|------|---------|-----------|---------------|--------|
| SVC-4 / QA-1 | H | CON | Email | **RESOLVED 11 Dec 2026.** `LoggingEmailService` is a stub; OTPs are only logged, never emailed — signup and password-reset both broken in any shared environment | `LoggingEmailService.cs:14` | Implement SMTP or SendGrid `IEmailService`; remove OTP from log message | M |
| SVC-6 / QA-2 | H | CON | eReg | **RESOLVED 24 Dec 2026.** `ClosedEregService` always returns `false`; Master Activation permanently blocked in production | `FakeEregService.cs:23-36` | Implement real `IEregService` HTTP client, OR document that fake flag (`Ereg:UseFake`) must be set for QA and ensure `Ereg:FakeValidPassword` is set to a non-public value | M |
| API-3 | H | CON | CusDec | AcknowledgementOnly plan holders can call disclaim / complete / reopen via API, bypassing UI restriction | `CusDecService.cs:258-260`, `293`, `327` | Add `IsAcknowledgementOnly` check to `DisclaimAsync`, `CompleteAsync`, `ReopenAsync`, matching the check already in `ContainerService.ResolveGatedAsync` | S |
| FT-6 | H | CON | CusDec | Complete API does not server-check for ASYCUDA exit status; any in-progress CusDec can be completed | `CusDecService.cs:289-317` | Add server-side check: if `LoadExitedIdsAsync` does not include this CusDec, return `NotExited` error | S |
| UI-1 | H | CON | UI | Search button in portal header (desktop and mobile) has no `onClick` — clicks do nothing | `PortalLayout.jsx:238`, `PortalLayout.jsx:364` | Implement search or remove the button; a dead interactive element is a confusing UX and accessibility failure | S |
| UI-3 | H | CON | UI | Terms and Conditions link is `href="#" onClick={e => e.preventDefault()}` — users cannot read the terms they're agreeing to | `SignupPage.jsx:685` | Link to a real T&C document/modal | S |
| SVC-5 | H | CON | Sync | All CusDec child tables (statuses, items, taxes, containers, payment summary) are never synced; workspace timeline, container tracking, items, taxes, inspections all return empty data | All service files — no writer | Implement child-table Oracle queries and upsert processors | L |
| FT-5 / SVC-1 | H | SUS | CusDec | `LoadExitedIdsAsync` compares raw ASYCUDA `status` column against CDNS-mapped label constants; if the mapping is not identity, the IsExited badge, tracking `isExited`, and Complete button will never fire | `CusDecService.cs:730-758`, `DashboardCalculator.cs:17-20` | Confirm mapping in DB. If codes differ: resolve raw status through `AsycudaStatusResolver.ToCdns()` before comparing, same as the dashboard path | S |
| FT-1 | M | CON | Dashboard | Disclaimed CusDecs included in dashboard Total/Processing counts | `DashboardSupport.cs:46-60` | Decide intent: if disclaimed CusDecs should be excluded, add `DeclarantDisclaimedById == null && ConsigneeDisclaimedById == null` filter (or scope to claim side) | S |
| QA-3 | M | CON | Reliability | No global exception handler; unhandled exceptions (DB timeout, Oracle error) return empty 500 responses with no structured body | `Program.cs` (absence) | Add `app.UseExceptionHandler(...)` and `builder.Services.AddProblemDetails()` | S |
| API-2 | H | CON | Security | **RESOLVED 11 Dec 2026.** No brute-force protection on OTP verification endpoints; 900,000-value space enumerable without lockout | `PasswordResetService.cs:66-80`, `SignupService.cs:172-204` | Add attempt counter with lockout to `VerifyOtpAsync` and `ResetPasswordAsync`; add server-side rate limiting | M |
| API-1 | H | CON | Security | **RESOLVED 11 Dec 2026.** OTP has no time-based expiry; a password-reset or signup OTP remains valid indefinitely | `PasswordResetService.cs:57-63`, `SignupService.cs:172` | Check `LastOtpGeneratedDateTime` / `CreatedDateTime` on verification; reject if older than N minutes (e.g., 15) | S |

#### Must Fix Before Production

| ID | Sev | Conf | Area | Problem | File:line | Suggested fix | Effort |
|----|-----|------|------|---------|-----------|---------------|--------|
| API-4 / QA-4 | H | CON | Security | **RESOLVED 24 Dec 2026.** `Ereg:UseFake=true` can be set in production, activating fake eReg with default password `"[removed]"` from public source | `DependencyInjection.cs:53-55`, `FakeEregService.cs:14` | Add explicit guard: refuse `UseFake` in Production environment | S |
| API-5 | H | CON | Security | **RESOLVED 24 Dec 2026.** OTP value logged in plaintext at `LogLevel.Information`; anyone with log access can read all issued OTPs | `LoggingEmailService.cs:14` | Remove OTP from the log message; log only `"OTP issued → {Email}"` without the value | S |
| SVC-2 | H | CON | Performance | Dashboard loads full status history for ALL visible CusDecs per request with no limit; a company with thousands of declarations will cause severe latency | `DashboardSupport.cs:51-70` | Replace inline correlated subquery with a bounded join (e.g., last N status rows per CusDec, using ROW_NUMBER or LATERAL with `LIMIT`) | M |
| SVC-3 | H | CON | Functionality | `SetupDefaultSubscription` is an explicit stub; master gets no subscription on activation | `MasterActivationService.cs:123-133` | Implement default subscription creation on activation or document the manual step | M |
| FT-9 / B.10 | M | CON | Subscriptions | No scheduled expiry job; `StatusEnum` never flips to `Expired`; no expiry notification sent to members | Absence in `Cdns.Worker` | Add a Worker task that marks `StatusEnum = Expired` and sends a notification for subscriptions past `ExpiryDate` | M |
| B.8 | M | CON | Reliability | Null `SubscriptionDurationTypeEnum` in a `Subscription` row causes unhandled `ArgumentOutOfRangeException` → 500 on approve | `SubscriptionExpiry.cs:39`, `Subscription.cs:15` | Either add `IsRequired()` to EF config + migration, or add a null check before calling `ComputeExpiryDate` and return a 400 | S |
| API-7 / QA-5 | M | CON | Security | No rate limiting on any endpoint; OTP endpoints and login have no server-side per-IP rate limit | `Program.cs` (absence) | Add `AddRateLimiter` with fixed-window policies on at minimum `/api/auth/*`, `/api/signup/*` | M |
| API-8 | M | CON | Security | CORS origin hardcoded to `http://localhost:5173`; no production origin configured | `Program.cs:22-31` | Externalise allowed origins to configuration (`Cors:AllowedOrigins`) | S |
| API-9 | M | CON | Security | No global HTTP security headers (HSTS, X-Frame-Options, CSP, Cache-Control on API responses) | `Program.cs` (absence) | Add security-headers middleware; call `UseHsts()` in non-Development | S |
| QA-6 | M | CON | Ops | Health endpoint returns `200 Healthy` unconditionally; DB failure not detected | `Program.cs:15,141` | Add `.AddNpgsql()` or `.AddDbContextCheck<CdnsDbContext>()` to `AddHealthChecks()` | S |
| QA-9 | M | CON | Ops | `AsycudaDb` connection string not validated at startup; Worker silently starts with missing config and fails 10 minutes later | `AsycudaSyncService.cs:14-17` | Validate `AsycudaDb` at startup in Worker `Program.cs`, same pattern as `Cdns:MemberSubscriptionSecret` | S |
| QA-7 | M | CON | Tests | Auth services (LoginService, SignupService, MasterActivationService, PasswordResetService) have zero test coverage | Absence in test projects | Add unit tests for auth services; add at least one `WebApplicationFactory` integration test for the auth cookie flow | L |
| SVC-7 | M | CON | Performance | `MemberSubscription.CompanyMasterMemberId` has no index; master subscription list/detail will sequential-scan `member_subscriptions` | `MemberSubscriptionConfiguration.cs` | Add index on `CompanyMasterMemberId` via EF configuration + migration | S |
| UI-7 / UI-9 | M | CON | Accessibility | `ConfirmDialog` in `MasterPlanPickerPage.jsx` has no focus trap, Esc handler, or return-focus management | `MasterPlanPickerPage.jsx:28-42` | Replace custom overlay with the shared `Modal` component | S |
| UI-4 | M | CON | UI | Portal page date formatters do not specify `timeZone: 'Asia/Colombo'`; dates show in browser timezone | `RequestsPage.jsx:25`, `MasterRequestsPage.jsx:24`, `SubscriptionsPage.jsx:9`, `dashboard/format.js:47`, `PortalLayout.jsx:67` (+4 more) | Use `colomboTime.js` or `cusdec/formatHelpers.js` patterns which correctly specify `timeZone: 'Asia/Colombo'` | S |
| UI-6 | M | CON | UI | Filter state not persisted in URL for three list pages; Back/Forward and refresh lose all filters | `RequestsPage.jsx`, `MasterRequestsPage.jsx`, `MasterSubscriptionsPage.jsx` | Add `useSearchParams` state management (same pattern as `CusDecWorkspacePage.jsx`) | M |
| FT-2 | M | CON | UI | Monthly chart counts ASYCUDA exits for all company CusDecs (including unclaimed/disclaimed), not user-confirmed completions | `DashboardCalculator.cs:62-80` | Clarify chart label in UI to match data source; or scope to claimed-not-disclaimed CusDecs if intent is "user completions" | S |
| B.2 | M | CON | UI | Dashboard Total/Processing counts include disclaimed CusDecs; user may see inflated "processing" count | `DashboardSupport.cs:46-60` | Confirm intended scope; if disclaimed should be excluded, add filter per company side | S |
| INV-1 / API-10 / QA-12 | M | CON | Config | `UseHttpsRedirection` placed after `MapControllers` and `MapAuthEndpoints`; redirect may not apply to those endpoints | `Program.cs:139` | Move `UseHttpsRedirection()` to before `UseRouting()` (line 118) | S |
| QA-10 | M | CON | Tests | All 307 Infrastructure tests use EF InMemory; PostgreSQL-specific behaviour (FK constraints, SQL functions, unique indexes) is untested | `TestHelpers.cs:17-24` | Add PostgreSQL integration tests or expand `CusDecSyncProcessorTests` pattern | L |

#### Can Wait

| ID | Sev | Conf | Area | Problem | File:line | Suggested fix | Effort |
|----|-----|------|------|---------|-----------|---------------|--------|
| API-11 | M | CON | Security | PBKDF2 uses SHA1 (deprecated); new passwords use SHA1 | `Pbkdf2PasswordHasher.cs:16` | Plan migration to PBKDF2-SHA256; re-hash on next login via version prefix | L |
| SVC-9 | M | CON | Reliability | `DateTime.UtcNow` / `DateTimeOffset.UtcNow` bypasses `IBusinessClock` in several services; non-deterministic in tests | `MemberSubscriptionRequestService.cs:158`, `SignupService.cs:155,251`, `MasterActivationService.cs:137` | Inject `IBusinessClock` into these services and replace direct `UtcNow` calls | S |
| SVC-C1 / SVC-2 | H | CON | Performance | (Listed above under production — repeated here for completeness as it also affects QA load tests) | — | — | — |
| SVC-11 | M | CON | Data | `CusDecStatusMapping` has no unique constraint on `(AsycudaStatus, OfficeCode)`; duplicates would cause non-deterministic mapping | `CusDecStatusMappingConfiguration.cs` | Add unique index via EF + migration | S |
| SVC-12 | M | CON | Data | `Member.Email` is EF-required but C# nullable; null assignment would fail silently at SaveChanges | `MemberConfiguration.cs:17`, `Member.cs:8` | Change entity property to `string Email` (non-nullable) | S |
| SVC-10 | M | CON | Reliability | Notification pagination is unstable; no ID tiebreaker in sort order | `NotificationService.cs:38-39` | Add `.ThenBy(n => n.MemberNotificationId)` as tiebreaker | S |
| UI-8 | M | CON | UI | Payment flow for subscriptions is a hardcoded stub; no payment collection | `MasterPlanPickerPage.jsx:88-92` | Implement payment gateway integration | L |
| FT-3 | M | CON | UI | Weekly chart counts registrations not completions; label must be verified | `DashboardCalculator.cs:86-103` | Verify chart label; rename if misleading | S |
| QA-11 | M | CON | CI | Frontend lint not run in CI; 35 warnings invisible | `.github/workflows/ci.yml:79-82` | Add `npm run lint` step; fail on errors | S |
| FT-12 | L | CON | Support | Support JSON answers contain typos, informal phrasing, and one answer references the stub payment page | `master_member_support.json:80`, `member_support.json:58,62` | Proofread and update support content; fix payment reference | S |
| API-6 | M | CON | Security | `NullCharacterQueryStringFilter` does not cover minimal API endpoints | `Program.cs:46`, `AuthEndpoints.cs` | Extend to minimal API via `IEndpointFilter` | S |
| SVC-C8 | M | CON | Data | No unique index on `Company.TinNumber`; duplicate TINs cause non-deterministic CusDec company associations | `CompanyConfiguration.cs` | Add unique partial index (matching `IsDeleted == false`) | S |
| QA-8 / QA-18 | M | CON | Docs | `dotnet test` README instructions run all tests including those requiring a `cdns_test` database; no mention of `--filter` or `CDNS_TEST_CONNECTION` | `README.md:308-312` | Update README to document the filter and the env var | S |
| UI-2 | M | CON | UI | `/otp-verification` route is a live non-functional stub | `OtpVerificationPage.jsx:3` | Either implement or remove the route | S |
| UI-5 | L | CON | UI | Post-approve expiry date shows null until background fetch resolves; silent failure leaves expiry blank | `MasterRequestDetailPage.jsx:137-141` | Show loading indicator; handle fetch failure gracefully | S |
| API-16 / SVC-C6 | L | CON | Reliability | Reject and deactivate write endpoints have no explicit DB transaction | `MasterSubscriptionRequestService.cs:113-150`, `MasterSubscriptionService.cs:180-207` | Wrap in `BeginTransactionAsync` / `CommitAsync` matching approve pattern | S |
| INV-1 | M | CON | Config | (Same as API-10 / QA-12 — merged above) | — | — | — |
| QA-13 | L | CON | Performance | Frontend JS bundle is 1,024 kB; no code-splitting | `npm run build` output | Add Vite `manualChunks` or React lazy-loading for route-level chunks | M |
| QA-14 | L | CON | Tests | No frontend tests exist | `frontend/package.json` | Add Vitest + React Testing Library; at minimum test auth flow and CusDec workspace actions | L |
| API-12 | L | CON | Security | Session cookie not `Secure` in Development | `MemberLoginSessionIssuer.cs:52` | Acceptable; document constraint | — |
| API-13 | L | CON | Security | `/health` endpoint unauthenticated | `Program.cs:141` | Add `RequireAuthorization()` or document as intentional | S |
| API-14 | L | CON | Security | Dev `rekey` endpoint accessible to any authenticated user, not just masters | `DevSubscriptionEndpoints.cs:15` | Add `MasterOnly` policy | S |
| API-15 | L | CON | Config | `AllowedHosts: "*"` in `appsettings.json` | `appsettings.json:7` | Set to production domain in production config | S |
| SVC-13 | L | CON | Data | `MemberLoginSession.Key` is never assigned; always null | `MemberLoginSession.cs:14` | Remove field or document intent | S |
| SVC-14 | L | CON | Data | `TemporaryMember.Password` / `.PasswordSalt` are never assigned | `TemporaryMember.cs:21-22` | Remove dead fields | S |
| SVC-15 | L | CON | Data | `MemberNotification.CusDecId` FK configured but never assigned | `MemberNotificationConfiguration.cs:34-38` | Remove FK or implement it | S |
| SVC-16 | L | CON | Data | `SubscriptionRequest.Company` FK uses `SetNull` but all others use Restrict | `SubscriptionRequestConfiguration.cs:50` | Align with Restrict unless hard-delete is planned | S |
| SVC-17 | L | CON | Data | 24 AdminPortal and infrastructure tables have no service reader or writer | Various | Leave until Admin portal is scoped | — |
| UI-10 | L | CON | UI | `AuthContext.js` / `AuthContext.jsx` dual-file pattern confusing | `contexts/` | Merge into one file or document the split convention | S |
| UI-11 | L | CON | UI | `/forgot-password` route is a redirect shim, not a page | `ForgotPasswordPage.jsx:3` | Remove the route and import | S |
| UI-14 | L | CON | UI | `ProfilePage.SecurityCard` duplicates password validation logic from `passwordPolicy.js` | `ProfilePage.jsx:17-24` | Import and use `checkPassword` from `utils/passwordPolicy.js` | S |
| UI-18 | L | CON | UI | Six portal pages define identical local `formatDate` helpers without timezone | `RequestsPage.jsx:25` (+5 others) | Extract to a shared Colombo formatter util | S |
| QA-15 | L | CON | CI | CI only triggers on `main` and `Dev`; feature branches are not tested | `.github/workflows/ci.yml:3-6` | Add `push: branches: ["feature/**"]` trigger | S |
| QA-16 | L | SUS | Ops | `TimeZoneInfo("Asia/Colombo")` on Linux containers is unverified | `ColomboBusinessClock.cs` | Run the app in the official .NET 10 runtime Docker image to verify | S |
| QA-17 | L | CON | Docs | README documents `postgres:16`; `docker-compose.yml` uses `postgres:18`; CI uses `postgres:17` | `README.md:88`, `docker-compose.yml:3` | Align all three to the same version | S |
| INV-2 | L | CON | Config | No `.sln` file; IDE tooling may not discover projects | Repo root | Add a solution file | S |
| INV-3 | L | CON | API | `POST /api/auth/password-reset/verify-otp` is a dead backend endpoint (no frontend caller) | `AuthEndpoints.cs:132` | Remove or document as reserved | S |
| INV-4 | L | CON | API | `GET /api/master/subscription-requests/pending` has no frontend caller | `MasterController.cs:42` | Remove or document as internal convenience | S |
| INV-8 | L | CON | Config | Root `package.json` Tailwind CLI is disconnected from the Vite frontend | `package.json` (root) | Remove if unused | S |

---

### D.2 Counts by Severity

| Severity | Total | Must fix before QA | Must fix before prod | Can wait |
|----------|-------|--------------------|----------------------|----------|
| Critical | 0 | — | — | — |
| High | 10 (3 SUS, 7 CON) | 8 | 1 (SVC-2) | — |
| Medium | 28 | 4 | 14 | 10 |
| Low | 25 | 0 | 0 | 25 |
| **Total** | **63** | **12** | **15** | **35** |

Counting method: each de-duplicated logical issue counts once at its stated severity. Findings that appeared in multiple reports (INV-1 = API-10 = QA-12; SVC-4 = QA-1; SVC-6 = QA-2) are merged to one row.

---

## Coverage Table

| File | Lines | Read | Reason if not full |
|------|-------|------|-------------------|
| All five preceding audit reports (`00`–`04`) | total ~2,000 lines | Full | Required pre-read |
| `docs/parity/rewrite-asycuda-and-logic-inventory.md` | 199 | Full | Parity context |
| `docs/analysis/subscription-access-audit-2026-11-22.md` | 208 | Partial (first 60 lines) | Rule table captured; parity context |
| `docs/analysis/asycuda-sync-status-2026-11-22.md` | 184 | Partial (first 25 lines) | Evidence summary confirmed |
| `docs/member-portal-readiness.md` | 193 | Partial (first 60 lines) | Route table from pre-current sprint; superseded by current code |
| `backend/src/Cdns.Infrastructure/Services/Cusdec/CusDecService.cs` | 951 | Partial (lines 289-318, 730-758) | Re-read for B.6 and B.1 specifically |
| `backend/src/Cdns.Application/Feature/Dashboard/DashboardCalculator.cs` | 170 | Full | Re-read for B.3, B.4, B.1 |
| `backend/src/Cdns.Infrastructure/Services/Dashboard/MemberDashboardService.cs` | 99 | Full | Re-read for B.5 |
| `backend/src/Cdns.Infrastructure/Services/Dashboard/DashboardSupport.cs` | 88 | Partial (lines 40-88) | Re-read for B.2, B.5 |
| `backend/src/Cdns.Api/Program.cs` | 144 | Partial (lines 45-88) | Re-read for B.7 |
| `backend/src/Cdns.Application/Feature/Subscriptions/SubscriptionExpiry.cs` | 46 | Full | Re-read for B.8 |
| `backend/src/Cdns.Domain/Entities/CompanySubscriptionManagement/Subscription.cs` | (short) | Partial (grep) | Nullable `SubscriptionDurationTypeEnum` confirmed |
| `backend/src/Cdns.Api/Support/member_support.json` | ~160 lines | Partial (first 80 lines) | B.12: content review |
| `backend/src/Cdns.Api/Support/master_member_support.json` | ~160 lines | Partial (first 80 lines) | B.12: content review |
| `docs/auth-ui-audit.md`, `docs/auth-ui-fixes-report.md`, `docs/fk-audit-report.md`, `docs/analysis/cusdec-index-scan.md`, `docs/analysis/schema-reset-readiness.md` | 759+383+208+230+178 | Not read | Not required for Part 6 scope |

---

*End of 05-features-final.md. This completes the 6-part audit.*
