# 03 — Frontend Audit

**Branch:** `feature/QA-Testing`  
**Commit:** `4792955f96869d055a762e0fca204c08071e4d40` ✓ matches inventory  
**Audit part 3 of 6 — read-only. No edits outside docs/audit/.**

---

## Section A — Route Table

All routes are defined in `frontend/src/App.jsx`.

### Route guards

| Guard component | File:line | Behaviour |
|----------------|-----------|-----------|
| `RedirectIfLoggedIn` | `App.jsx:59` | Shows `LoadingScreen` while `loading`; redirects authenticated users to `/${user.portal.toLowerCase()}/dashboard`; otherwise renders children |
| `PortalGuard` | `App.jsx:67` | Shows `LoadingScreen` while `loading`; redirects unauthenticated to `/login`; redirects wrong-portal users to their own portal; otherwise renders `<PortalLayout portal={portal}>` |
| `SmartRedirect` | `App.jsx:78` | Catch-all: authenticated → own portal, otherwise → `/login` |

### Auth routes

| Path | Component | Guard | Roles |
|------|-----------|-------|-------|
| `/login` | `LoginPage` | `RedirectIfLoggedIn` | Unauthenticated only (redirects if logged in) |
| `/signup` | `SignupPage` | `RedirectIfLoggedIn` | Unauthenticated only |
| `/master-activation` | `MasterActivationPage` | None | Anyone (transient flow; guard deliberately absent) |
| `/otp-verification` | `OtpVerificationPage` | None | Anyone — **stub page** (see UI-2) |
| `/forgot-password` | `ForgotPasswordPage` | None | Anyone — **immediately redirects to `/login`** (see UI-13) |

### Member portal routes (prefix `/member`, guard `PortalGuard portal="Member"`)

| Path | Component | Guard | Roles |
|------|-----------|-------|-------|
| `/member` (index) | `Navigate to dashboard` | PortalGuard | Member only |
| `/member/dashboard` | `MemberDashboard` | PortalGuard | Member only |
| `/member/cusdecs` | `SubscriptionPickerPage portal="member"` | PortalGuard | Member only |
| `/member/containers` | `SubscriptionPickerPage portal="member" feature="containers"` | PortalGuard | Member only |
| `/member/subscriptions` | `SubscriptionsPage` | PortalGuard | Member only |
| `/member/requests` | `RequestsPage` | PortalGuard | Member only |
| `/member/requests/new` | `NewRequestPage` | PortalGuard | Member only |
| `/member/requests/:id` | `RequestDetailPage` | PortalGuard | Member only |
| `/member/cusdec/:subscriptionId` | `CusDecWorkspacePage portal="member"` | PortalGuard | Member only |
| `/member/containers/:subscriptionId` | `ContainersPage portal="member"` | PortalGuard | Member only |
| `/member/notifications` | `NotificationsPage portal="member"` | PortalGuard | Member only |
| `/member/support` | `SupportPage portal="member"` | PortalGuard | Member only |
| `/member/profile` | `ProfilePage portal="member"` | PortalGuard | Member only |

### Company portal routes (prefix `/company`, guard `PortalGuard portal="Company"`)

| Path | Component | Guard | Roles |
|------|-----------|-------|-------|
| `/company` (index) | `Navigate to dashboard` | PortalGuard | Master only |
| `/company/dashboard` | `CompanyDashboard` | PortalGuard | Master only |
| `/company/cusdecs` | `SubscriptionPickerPage portal="company"` | PortalGuard | Master only |
| `/company/containers` | `SubscriptionPickerPage portal="company" feature="containers"` | PortalGuard | Master only |
| `/company/cusdec/:subscriptionId` | `CusDecWorkspacePage portal="company"` | PortalGuard | Master only |
| `/company/containers/:subscriptionId` | `ContainersPage portal="company"` | PortalGuard | Master only |
| `/company/members` | `ComingSoon title="Members & Subscriptions"` | PortalGuard | Master only — **stub** |
| `/company/requests` | `MasterRequestsPage` | PortalGuard | Master only |
| `/company/requests/:id/plans` | `MasterPlanPickerPage` | PortalGuard | Master only |
| `/company/requests/:id` | `MasterRequestDetailPage` | PortalGuard | Master only |
| `/company/subscriptions` | `MasterSubscriptionsPage` | PortalGuard | Master only |
| `/company/subscriptions/:id` | `MasterSubscriptionDetailPage` | PortalGuard | Master only |
| `/company/payments` | `ComingSoon title="Payments"` | PortalGuard | Master only — **stub** |
| `/company/notifications` | `NotificationsPage portal="company"` | PortalGuard | Master only |
| `/company/support` | `SupportPage portal="company"` | PortalGuard | Master only |
| `/company/profile` | `ProfilePage portal="company"` | PortalGuard | Master only |

**Catch-all:** `*` → `SmartRedirect` (`App.jsx:139`).

**Route guard correctness:** `PortalGuard` correctly isolates Member and Master users by comparing `user.portal` against the portal prop. A Member navigating to `/company/…` is redirected to `/member/dashboard` and vice versa. CONFIRMED (`App.jsx:71-73`).

**Missing 403/404 routes:** There are no dedicated `/404` or `/403` pages. The `SmartRedirect` catch-all covers unknown paths, redirecting to the portal dashboard (authenticated) or `/login` (unauthenticated). Pages with invalid numeric IDs (e.g. `/member/requests/abc`) handle the case in-component via `useNumericIdParam` returning null, which renders a Navigate to the list page.

---

## Section B — Page-by-page Analysis

### B.1 LoginPage (`frontend/src/pages/auth/Login/LoginPage.jsx`)

**What the user can do:** Sign in with username/password; request a password-reset code (forgot-password view); enter OTP + new password together (reset view); land on a success screen after reset.

**API calls:**
- `POST /api/auth/login` (`LoginPage.jsx:124`)
- `GET /api/auth/me` via `refreshUser()` after successful login (`LoginPage.jsx:131`)
- `POST /api/auth/password-reset/forgot-password` (`LoginPage.jsx:167`)
- `POST /api/auth/password-reset/reset-password` (`LoginPage.jsx:207`)

**Loading, empty, error states:**
- Login: spinner overlay after 300 ms anti-flash delay (`LoginPage.jsx:121`). Error banners for `invalid`, `locked`, `network`, plus inline field errors for empty username/password.
- Forgot: loading state on button text. Error banner for API errors; inline error for empty field.
- Reset: loading state on button. Field-level errors for short OTP and weak password.
- After reset: `resetDone` view with success animation; no auto-redirect to login (user must click "Back to sign in").

**Buttons and forms:** `handleLogin` triggered by `form onSubmit`; double-submit protected via `loginLoading` flag (`LoginPage.jsx:67`, `344`). "Forgot password?" button transitions view, no API call. "Sign in" navigates to portal dashboard on success. Reset form is a single step (OTP + new password together) — the separate `POST /api/auth/password-reset/verify-otp` backend endpoint is never called (see INV-3 in inventory).

**Validation:** Client-side: empty-field checks before submit. Server-side error codes `AccountLocked`, `WeakPassword` are mapped to user messages.

**Double-submit protection:** CONFIRMED — `disabled={loginLoading}` on submit button; `disabled={forgotLoading}`, `disabled={resetLoading}` on respective buttons.

**Stale response handling:** `handleLogin` clears the overlay in `finally`. Timer refs cleaned up on unmount via `timerRefs` (`LoginPage.jsx:83-93`).

**URL state / back/forward/refresh:** Page has no URL state. Views (`login`/`forgot`/`reset`/`resetDone`) are local state only — Back button from `/login` navigates away from the app.

**401/403/404/423 handling:**  
- 401 from `/api/auth/login` is exempt from the global 401 redirect (`api.js:8`); mapped to `invalid` or `locked` error based on code.  
- 423 as an HTTP status is not explicitly handled; the backend returns 401 with `code: 'AccountLocked'`.

**Hard-coded / placeholder data:** None.

**Dates in Colombo:** No dates displayed.

**Inline SVG violation (UI rules):** `LoginPage.jsx:513-521` renders an inline SVG checkmark (`<svg>…<polyline …className="auth-success-check"/>`) in the `resetDone` view. The project rule says icons come from a React icon library, not inline SVGs. `aria-hidden="true"` is present. **Low severity (UI-14).**

---

### B.2 SignupPage (`frontend/src/pages/auth/Signup/SignupPage.jsx`)

**What the user can do:** 4-step member signup: (1) verify company TIN, (2) enter personal details + agree to terms, (3) verify email OTP, (4) set password → landing on a success screen.

**API calls:**
- `POST /api/signup/verify-tin` (`SignupPage.jsx:285`)
- `POST /api/signup/register` — initial (`SignupPage.jsx:324`), resend OTP (`SignupPage.jsx:381`)
- `POST /api/signup/verify-otp` (`SignupPage.jsx:360`)
- `POST /api/signup/set-password` (`SignupPage.jsx:411`)

**Loading, empty, error states:** Per-step error banners with Lucide icons; `auth-banner--error` or `--warning`. Loading spinners on submit buttons. TIN-warning codes show a contextual warning without blocking (user sees the warning but can't proceed).

**Buttons and forms:** Double-submit protected via `loading` flag (`SignupPage.jsx:210`). Resend OTP has a 30-second countdown cooldown (`SignupPage.jsx:388-395`). "Continue to your dashboard" triggers `refreshUser()` then `window.location.assign()` for a full page reload on success.

**Validation:** Client-side field validation on blur and on submit for all 7 detail fields. `checkPassword` from `passwordPolicy.js` validates password on step 4. Confirm-password mismatch shown inline on change.

**Dead link — Terms and Conditions (UI-3 — High):** `SignupPage.jsx:685`:
```jsx
<a href="#" onClick={e => e.preventDefault()}>Terms and Conditions</a>
```
Users click "Terms and Conditions" and nothing happens — no page, no modal, no external link. Users are agreeing to terms they cannot read. CONFIRMED at `SignupPage.jsx:685`.

**Hardcoded / placeholder:** `TODO(accountType)` comment at `SignupPage.jsx:196-199` and `676-677` — account type dropdown is hidden because the backend `RegisterRequest` doesn't have an `AccountType` field yet. This is intentional deferral.

**URL state:** Step is local state only — refreshing the page returns to step 1.

**Inline SVG violation (UI rules):** `SignupPage.jsx:464-473` has inline SVG checkmark in SUCCESS state (same pattern as LoginPage). **Low (UI-14).**

**Dates in Colombo:** No dates displayed.

---

### B.3 MasterActivationPage (`frontend/src/pages/auth/MasterActivation/MasterActivationPage.jsx`)

**What the user can do:** Two-step Master activation: (1) fill profile (name, mobile, NIC, designation), (2) set password. Triggered from login when backend returns `type: 'masterActivationRequired'` with an `activationToken`.

**API calls:**
- `POST /api/auth/master-activation/profile` (`MasterActivationPage.jsx:123`)
- `POST /api/auth/master-activation/password` (`MasterActivationPage.jsx:157`)

**Loading, error states:** Single `error` string shown in a banner. `fieldErrors` map shown per field. `loading` disables the submit button.

**Double-submit protection:** CONFIRMED — `disabled={loading}`.

**Missing token handling:** If `activationToken` is absent (URL loaded without query param), renders a "Invalid Activation Link" message immediately without an API call. CONFIRMED (`MasterActivationPage.jsx:94-105`).

**URL state:** `activationToken` is read from `?token=…` search param. The step (`profile`/`password`) is local state — refreshing mid-flow returns to step 1 (profile), but the `activationToken` is preserved in the URL so the user can re-submit profile.

**Confirm password mismatch:** Shown inline on `confirmPw.length > 0 && confirmPw !== password` check (`MasterActivationPage.jsx:323-325`), not on submit.

---

### B.4 OtpVerificationPage (`frontend/src/pages/auth/OtpVerification/OtpVerificationPage.jsx`)

**What the user can do:** Nothing. This is a stub.

The page renders:
```jsx
<h2>Verify OTP</h2>
<p>OTP verification form — coming soon.</p>
```
No form, no API calls, no navigation. The route `/otp-verification` is live and reachable. **Medium severity (UI-2).**

---

### B.5 ForgotPasswordPage (`frontend/src/pages/auth/ForgotPassword/ForgotPasswordPage.jsx`)

Renders `<Navigate to="/login" replace />` immediately. The route `/forgot-password` exists but is functionally dead — always bounces to `/login`. The forgot-password flow is fully embedded in `LoginPage` as a view transition. **Low (UI-13).**

---

### B.6 MemberDashboard (`frontend/src/pages/member/MemberDashboard.jsx`)

**What the user can do:** View workspace activity, clearance stats, priority notifications stream, subscription quota. Navigate to new subscription request via header button.

**API calls:** `GET /api/member/dashboard-summary` via `useDashboardSummary` hook (`MemberDashboard.jsx:13`).

**Loading, error states:** Dashboard components receive `loading` boolean and render `Skeleton` placeholders. `DashboardError` shown with retry on API failure.

**Empty state:** Dashboard components handle null `summary` gracefully with `??` defaulting.

**Dates in Colombo:** `PriorityStream` uses `format.formatDateTime` from `dashboard/format.js`. That function does **not** specify `timeZone: 'Asia/Colombo'` — will use browser local timezone. `SubscriptionQuota` uses `formatDate` from the same file — same issue. **Medium (UI-4, see also Section E).**

---

### B.7 CompanyDashboard (`frontend/src/pages/company/CompanyDashboard.jsx`)

**What the user can do:** View subscription status overview (pending/active/expired tiles that link to filtered lists), workspace activity, clearances, notifications stream, payment summary. Create a new subscription request or navigate to pending requests via header buttons.

**API calls:**
- `GET /api/company/dashboard-summary` via `useDashboardSummary` (`CompanyDashboard.jsx:49`)
- `POST /api/master/subscription-requests` on "New subscription" click (`CompanyDashboard.jsx:58`)

**Post-create navigation:** On success, navigates to `/company/requests/${result.requestId}/plans` with `state: { type: 'Consignee' }`. On failure, shows inline error.

**Double-submit protection:** CONFIRMED — `disabled={creating}`.

**Error state dismissal:** `createError` is set on failure but there is no dismiss button or timeout — it stays visible until the user navigates away or retries. **Low — no dismiss mechanism.**

**Dates in Colombo:** Same `dashboard/format.js` issue as MemberDashboard (UI-4).

---

### B.8 SubscriptionsPage (`frontend/src/pages/member/subscriptions/SubscriptionsPage.jsx`)

**What the user can do:** View list of active subscriptions. Each card shows company, TIN, plan, duration, expiry. Navigate to CusDec workspace or Containers for each subscription.

**API calls:** `GET /api/member/subscriptions` (`SubscriptionsPage.jsx:50`).

**Loading, empty, error states:** 3 skeleton cards during load. `EmptyState` with "No active subscriptions" and CTA when empty. Error state with retry.

**Dates in Colombo:** `formatDate` defined locally at `SubscriptionsPage.jsx:9-12` as `new Date(iso).toLocaleDateString('en-GB', ...)` **without** `timeZone: 'Asia/Colombo'`. Will show expiry date in browser timezone. **Medium (UI-4).**

**Double-submit protection:** N/A — read-only page with no mutations.

---

### B.9 RequestsPage (`frontend/src/pages/member/requests/RequestsPage.jsx`)

**What the user can do:** List and filter member subscription requests. Filter by company/request number, status. Paginate. Navigate to request detail.

**API calls:** `GET /api/member/subscription-requests` with filter and page params (`RequestsPage.jsx:57`).

**Filter state NOT in URL (UI-6):** Search, status, and page are stored in `appliedSearch`, `appliedStatus`, `page` local state — not URL params. Refreshing the page or using browser Back/Forward resets filters to defaults. **Medium (UI-6).**

**Loading, empty, error states:** "Loading…" text (`aria-busy="true"`). `EmptyState` for empty results. Error state with retry.

**Dates in Colombo:** Local `formatDate` at `RequestsPage.jsx:25-27` without timezone. **Medium (UI-4).**

**Double-submit protection:** N/A — read-only.

---

### B.10 NewRequestPage (`frontend/src/pages/member/requests/NewRequestPage.jsx`)

**What the user can do:** Look up a company by TIN (non-submit button click or Enter), select subscription type (Declarant/Consignee), add an optional note, submit the request.

**API calls:**
- `GET /api/member/companies/lookup?tin=…` (`NewRequestPage.jsx:25`)
- `POST /api/member/subscription-requests` (`NewRequestPage.jsx:39`)

**Loading, empty, error states:** Lookup shows "Looking up…" while in progress. Found company shown as a success box (`role="status"`). "Not found" and generic error shown as `role="alert"` paragraphs.

**Validation:** `canSubmit = foundCompany && subType && submitStatus !== 'submitting'` guards submit. Looking up with an empty TIN is blocked (`if (!tin.trim()) return`).

**Double-submit protection:** CONFIRMED — `submitStatus !== 'submitting'` via `disabled`.

**Missing validation:** No client-side TIN format validation on the lookup input (e.g. not checking 9-digit format). The server returns `CompanyNotFound` for any invalid TIN.

**URL state:** No state in URL.

---

### B.11 RequestDetailPage (`frontend/src/pages/member/requests/RequestDetailPage.jsx`)

**What the user can do:** View details of a subscription request. Cancel if status is Pending.

**API calls:**
- `GET /api/member/subscription-requests/${id}` (`RequestDetailPage.jsx:45`)
- `POST /api/member/subscription-requests/${id}/cancel` (`RequestDetailPage.jsx:55`)

**404 handling:** `err.status === 404` → renders "not found" card (`RequestDetailPage.jsx:47`). `id === null` (non-numeric) → `<Navigate to="/member/requests">` (`RequestDetailPage.jsx:67`).

**Cancel confirmation:** Two-step: "Cancel request" → confirm dialog → "Yes, cancel" / "Keep request". Double-submit: `disabled={cancelling}`. After cancel, locally updates `req.status` to `'Cancelled'` without refetching.

**Dates in Colombo:** Local `formatDate` at `RequestDetailPage.jsx:9-12` without timezone. **Medium (UI-4).**

**Stale response handling:** `alive` flag in useEffect cleanup. CONFIRMED.

---

### B.12 NotificationsPage (`frontend/src/pages/member/notifications/NotificationsPage.jsx`)

**What the user can do:** View paginated notifications grouped by Colombo day (Today/Yesterday/Earlier). Mark all as read.

**API calls:**
- `GET /api/${portal}/notifications?page=…` (`NotificationsPage.jsx:39`)
- `POST /api/${portal}/notifications/mark-all-read` (`NotificationsPage.jsx:55`)

**Loading, empty, error states:** Skeleton rows on load. Error state with retry. "No notifications yet" empty state. "You're all caught up" text when unread count = 0.

**Double-submit protection:** `disabled={unread === 0 || marking || loading}` on mark-all button. CONFIRMED.

**After mark-all:** Calls `load(page)` to refresh list, then `refreshUnread()` to clear header bell dot. CONFIRMED.

**Dates in Colombo:** Uses `relativeTime` and `colomboDateTime` from `colomboTime.js`. CONFIRMED correct — both specify `timeZone: COLOMBO`. Grouping uses `groupLabel` which also uses Colombo. ✓

**Pagination:** `DotPagination` component. Page is local state only — not in URL.

**Shared between portals:** `portal` prop drives the base URL (`/api/${portal}/notifications`). Both member and company versions use the same component. CONFIRMED correct.

---

### B.13 SupportPage (`frontend/src/pages/member/support/SupportPage.jsx`)

**What the user can do:** Navigate a guided help tree by clicking options; search help topics with keyword matching; view a plain-text phone contact.

**API calls:** `GET /api/${portal}/support` (`SupportPage.jsx:38`).

**Loading, empty, error states:** 4 skeleton rows on load. Error state with retry. Empty state if tree returns no data.

**Search:** Client-side, strips HTML from labels/responses via regex before comparing. No API call per keystroke.

**renderAnswer safety:** `renderAnswer` in `components/support/renderAnswer.jsx` builds a node tree and renders only allowed tags (`ul`, `ol`, `li`, `p`, `b`, `strong`, `i`, `em`, `br`) — **no `dangerouslySetInnerHTML`**. CONFIRMED safe.

**Shared between portals:** `portal` prop drives the API URL. Used by both portals.

**Key stability:** `results.map((leaf, i) =>` uses index `i` as React key — `SupportPage.jsx:143`. If results change order (they won't, since they're filtered), reconciliation could stutter. **Low (UI-17).**

---

### B.14 ProfilePage (`frontend/src/pages/member/profile/ProfilePage.jsx`)

**What the user can do:** View profile details (read-only). Upload/change/remove profile photo. Change password. Set a separate notification email.

**API calls:**
- `GET /api/${portal}/profile` (`ProfilePage.jsx:52`)
- `POST /api/${portal}/profile/change-password` (`ProfilePage.jsx:224`)
- `PUT /api/${portal}/profile/notification-email` (`ProfilePage.jsx:278`)
- `POST /api/${portal}/profile/photo` (`ProfilePage.jsx:122`)
- `DELETE /api/${portal}/profile/photo` (`ProfilePage.jsx:138–147`)

**Photo validation:** Client-side MIME type and size check (JPG/PNG/WebP, ≤2 MB) before upload. Server error codes `ImageTooLarge`/`InvalidImage` mapped to user messages. 413 HTTP status also mapped to "too large". CONFIRMED.

**Password change:** Client-side: issues array computed from `passwordIssues()` (duplicated password policy logic — not using shared `checkPassword` from `passwordPolicy.js`). Mismatch check on `confirm` field. `SameAsCurrent` check client-side. Server errors `IncorrectCurrentPassword`, `SameAsCurrent`, `WeakPassword`, `AccountLocked` mapped.

**Notification email:** `NotificationEmailCard` correctly handles empty string as "use account email". Deduplicates saves: button disabled when value unchanged. Server error `InvalidEmail` mapped inline.

**Double-submit protection:** All three mutation cards use a `busy` flag. CONFIRMED.

**Shared between portals:** `portal` prop drives base URL `/api/${portal}/profile`. Used by both Member and Company portals.

**Photo cache busting:** `bumpPhotoVersion()` from `PortalChromeContext` increments a version counter, re-fetches user via `refreshUser()`, and invalidates the avatar in both the rail and the profile card. CONFIRMED.

**Dates in Colombo:** No dates displayed in profile.

**Duplicate password policy:** `ProfilePage.jsx:17-24` defines `passwordIssues()` locally instead of importing `checkPassword`/`PASSWORD_RULES` from `utils/passwordPolicy.js`. The logic is equivalent but it's duplicated. **Low (UI-18).**

---

### B.15 MasterRequestsPage (`frontend/src/pages/company/requests/MasterRequestsPage.jsx`)

**What the user can do:** List and filter all subscription requests submitted to companies the master administers. Filters: status, request number, member email, free text, date range.

**API calls:** `GET /api/master/subscription-requests` with filter params (`MasterRequestsPage.jsx:59`).

**Filter state NOT in URL (UI-6):** All filters and page are local state. Refreshing resets filters.

**Dates in Colombo:** Local `formatDate` without timezone. **Medium (UI-4).**

**Double-submit protection:** N/A — read-only.

---

### B.16 MasterRequestDetailPage (`frontend/src/pages/company/requests/MasterRequestDetailPage.jsx`)

**What the user can do:** View a member's subscription request. If Pending: reject (with required comment) or approve (by selecting a plan from an inline picker).

**API calls:**
- `GET /api/master/subscription-requests/${id}` (`MasterRequestDetailPage.jsx:72`)
- `GET /api/master/subscription-requests/${id}/plans` — fired only if status is Pending (`MasterRequestDetailPage.jsx:79`)
- `POST /api/master/subscription-requests/${id}/reject` (`MasterRequestDetailPage.jsx:109`)
- `POST /api/master/subscription-requests/${id}/approve` (`MasterRequestDetailPage.jsx:132`)
- `GET /api/master/subscriptions/${result.memberSubscriptionId}` — background fetch for expiry date (`MasterRequestDetailPage.jsx:139`)

**Approve flow (UI-5):** After approval, a background GET is fired for the subscription's expiry date. Until it resolves, `approveSuccess.expiryDate` is `null`. The UI shows "Expires [null expiry date]" until the second call returns. This is cosmetic but could confuse users. If the second call fails, expiry stays null silently. **Low (UI-5).**

**409 conflict handling:** Both reject and approve handle `err.status === 409` explicitly, showing "no longer pending" message and updating local `req.status` to `'Processed'`. CONFIRMED.

**Plans error state:** Retry button in `mrd-approve-err` shown when plans fail to load.

**Reject validation:** Comment required (`!rejectComment.trim() || rejecting`) — guards button. CONFIRMED.

**Dates in Colombo:** Local `formatDate` without timezone. **Medium (UI-4).**

---

### B.17 MasterPlanPickerPage (`frontend/src/pages/company/requests/MasterPlanPickerPage.jsx`)

**What the user can do:** Choose a subscription plan from a tab-based grid (Consignee vs Declarant). Confirm selection via a dialog, then proceed to a "ConfirmationScreen" showing plan details and a fake payment card.

**API calls:**
- `GET /api/master/subscription-requests/${id}/plans` (`MasterPlanPickerPage.jsx:136`)
- `POST /api/master/subscription-requests/${id}/approve` with `{ planId }` (`MasterPlanPickerPage.jsx:55`)

**ConfirmDialog accessibility gap (UI-9 — Medium):** `MasterPlanPickerPage.jsx:28-42`:
```jsx
<div className="mpp-overlay" role="dialog" aria-modal="true">
  <div className="mpp-dialog">…</div>
</div>
```
This custom overlay lacks: (a) focus trap — Tab exits the dialog, (b) Esc key handler, (c) return-focus management on close, (d) `aria-labelledby`. The shared `Modal` component implements all four correctly. **Medium (UI-9).**

**Payment placeholder (UI-10):** `ConfirmationScreen` has a "Payment" `Card` that shows either "This is a free plan. No payment required." or "Online payment is not yet available. Please contact your administrator to arrange payment." — the payment flow is unimplemented. **Medium (UI-10).**

**Tab correction after API:** The page seeds `activeTab` from router `state.type` (feels instant), then corrects it from the API response (`setActiveTab(data.requestType === 'Declarant' ? 'Declarant' : 'Consignee')`). This prevents the user seeing the wrong tab content momentarily. CONFIRMED.

**isSelf redirect:** If `data.isSelf === false` (this is a member-initiated request, not a self-subscription), the page redirects to the detail page. CONFIRMED (`MasterPlanPickerPage.jsx:162-164`).

**Back button on error:** `navigate(-1)` — fragile if the page was navigated to directly (e.g. refresh after a deep link). Low risk in practice since it's only shown on load failure.

---

### B.18 MasterSubscriptionsPage (`frontend/src/pages/company/subscriptions/MasterSubscriptionsPage.jsx`)

**What the user can do:** List and filter all issued subscriptions. Filters: status, subscription number, member email, free text, date range.

**API calls:** `GET /api/master/subscriptions` with filter params.

**Filter state NOT in URL (UI-6):** Same issue as request pages.

**Dates in Colombo:** Local `formatDate` without timezone. **Medium (UI-4).**

---

### B.19 MasterSubscriptionDetailPage (`frontend/src/pages/company/subscriptions/MasterSubscriptionDetailPage.jsx`)

**What the user can do:** View full subscription details. If Active: deactivate with a required comment.

**API calls:**
- `GET /api/master/subscriptions/${id}`
- `POST /api/master/subscriptions/${id}/deactivate` with `{ comment }`

**Deactivate flow:** Two-step: button → confirm form with required comment → "Yes, deactivate". 409 conflict shown as `deactivateConflict` message. CONFIRMED.

**Status history:** Rendered as a card below the details when `sub.statusHistory.length > 0`. History dates use local `formatDateTime` at `MasterSubscriptionDetailPage.jsx:14-18` **without** timezone. **Medium (UI-4).**

---

### B.20 SubscriptionPickerPage (`frontend/src/features/cusdec/SubscriptionPickerPage.jsx`)

**What the user can do:** Choose a subscription to open its CusDec or Containers workspace. If only one subscription exists, auto-navigates to it.

**API calls:** `GET /api/cusdec/subscriptions` via `getSubscriptions()`.

**Auto-navigation:** When exactly 1 subscription exists, the page immediately `navigate(…, { replace: true })` to the workspace. CONFIRMED.

**Empty state:** Different text for Member ("send a subscription request") vs Company ("view subscriptions"). **Intentional.**

**Dates in Colombo:** Uses `formatDate` from `formatHelpers.js` which correctly specifies `timeZone: COLOMBO`. ✓

---

### B.21 CusDecWorkspacePage (`frontend/src/features/cusdec/CusDecWorkspacePage.jsx`)

**What the user can do:** View declarations for a subscription across three tabs (Tracking, Completed, Disclaimed). Filter by search, CusDec number, counterparty TIN, office, date range. Sort. Paginate (4 per page). Acknowledge, Disclaim, Reopen declarations. Open CusDec modal for Details/Tracking.

**API calls** (via `cusdecApi.js`):
- `GET /api/cusdec/subscriptions` — to populate subscription switcher strip
- `GET /api/cusdec/${subId}` — subscription strip data
- `GET /api/cusdec/${subId}/offices` — filter office dropdown
- `GET /api/cusdec/${subId}/cusdecs?…` — list (via `useCusDecList`)
- `POST /api/cusdec/${subId}/cusdecs/${id}/acknowledge`
- `POST /api/cusdec/${subId}/cusdecs/${id}/disclaim`
- `POST /api/cusdec/${subId}/cusdecs/${id}/complete`
- `POST /api/cusdec/${subId}/cusdecs/${id}/reopen`
- `GET /api/cusdec/${subId}/cusdecs/${id}` — detail (via modal)
- `GET /api/cusdec/${subId}/cusdecs/${id}/timeline` — tracking timeline (via modal)

**URL state:** `tab` and `page` stored in search params. Filter changes reset `page` to 1. `useSearchParams` with `replace: true` on filter changes. Back/Forward correctly restores tab and page. CONFIRMED.

**Loading, empty, error states:** First load shows skeleton cards. Subsequent loads dim existing cards with a progress bar. Error state with retry. Empty state distinguishes filters-active from no-data. Gate blocked states for subscription issues.

**Stale response handling:** `useCusDecList` uses `reqIdRef` counter to discard out-of-order responses. `alive` boolean guards the strip/offices/subscriptions fetch. CONFIRMED.

**busyCardId guard:** Prevents any action while another card's action is in flight (`if (busyCardId !== null) return`). CONFIRMED.

**Gate error handling:** `isGateError` checks gate error codes. `SubscriptionNotFound` navigates back to picker. Other gate codes show a `gateBlocked` card. CONFIRMED.

**After action:** `afterAction` optimistically updates the list (keeps in view or removes from view based on tab), highlights the card, then background-refetches strip counts after 400 ms. CONFIRMED.

**containersBlocked dead return value (UI-11 — Medium):** `useCusDecList.js:71` returns `containersBlocked` from the hook. `CusDecWorkspacePage.jsx:490-493` reads `strip?.containersBlocked` from the strip API response instead, never from the hook. The `containersBlocked` returned by `useCusDecList` is never consumed. CONFIRMED.

```js
// CusDecWorkspacePage.jsx:490-493
const containersEnabled =
  cusDecFeatures.containers &&
  strip?.onlyForAcknowledgement === false &&
  strip?.containersBlocked === false;
```

The `containersBlocked` from `useCusDecList` (line 240 destructuring) is not in the destructuring, confirming it is dead.

**Keyboard navigation for tabs:** `handleTabKeyDown` implements ArrowLeft/Right/Home/End/Enter/Space per ARIA authoring practices. CONFIRMED.

**Dates in Colombo:** Uses `formatHelpers.js` which specifies `timeZone: COLOMBO`. ✓

---

### B.22 CusDecModal (`frontend/src/features/cusdec/CusDecModal.jsx`)

**What the user can do:** View declaration details (Parties, Status & Shipment, Items with expandable tax lines, Inspections). View tracking timeline. Acknowledge from modal. Complete from modal (only if `isExited === true && state === 'inprogress'`).

**API calls** (via `cusdecApi.js`):
- `GET /api/cusdec/${subId}/cusdecs/${id}` — detail
- `GET /api/cusdec/${subId}/cusdecs/${id}/timeline` — tracking

**AbortController:** Both fetches use `AbortController`, cancelled on `item.cusDecId` change or modal close. CONFIRMED.

**Tab sections:** Details tab shows PartiesCard, StatusShipmentCard, ItemsCard, InspectionsCard (only if inspections). Tracking tab shows either `TrackingLockedPreview` (new state) or `TrackingTab`. CONFIRMED.

**Disclaimed items:** Only "Details" tab shown; Tracking tab hidden. CONFIRMED (`CusDecModal.jsx:165-167`).

**Complete button:** Only shown when `activeTab === 'tracking'` AND `timelineData?.isExited === true` AND `timelineData?.state === 'inprogress'`. `COMPLETE_REQUIRES_EXIT = true` from `features.js`. CONFIRMED.

**Accessibility:** Uses shared `Modal` component (focus trap, Esc, return focus). Tab navigation with keyboard via `handleTabKeyDown`. `role="tablist"` / `role="tab"` with `aria-selected`. CONFIRMED.

**Items tax expansion:** Expandable rows with `aria-expanded`, `aria-controls`, `aria-label` for expand button. Desktop table and mobile cards rendered separately — the table is hidden on mobile via CSS. CONFIRMED.

**Dates in Colombo:** Uses `formatHelpers.js` which specifies `timeZone: COLOMBO`. ✓

---

### B.23 ContainersPage (`frontend/src/features/containers/ContainersPage.jsx`)

**What the user can do:** View containers for a subscription with search/location/status filters. Navigate to CusDec workspace via a chip. Open container detail/tracking modal.

**API calls** (via `containersApi.js`):
- `GET /api/cusdec/subscriptions` — via `getSubscriptions()`
- `GET /api/cusdec/${subId}` — strip
- `GET /api/cusdec/${subId}/containers?…` — list
- `GET /api/cusdec/${subId}/containers/${id}` — detail (via modal)
- `GET /api/cusdec/${subId}/containers/${id}/status` — history (via modal)

**URL state:** `page`, `search`, `location`, `status` stored in URL. The debounce sync between input state and URL is elaborate but correct — `lastWrittenRef` distinguishes the debouncer's own write landing from an external Back/Forward navigation, preventing filters from being overwritten on Back. CONFIRMED.

**CusDec filter chip:** `?cusdec=<id>` from navigation context. The chip can be removed via "Remove filter" button. 404 for the cusdec ID shows a warning, not a redirect. CONFIRMED.

**StaleResponse handling:** `reqIdRef` counter per request. CONFIRMED.

**Dates in Colombo:** Uses `formatHelpers.js` which specifies `timeZone: COLOMBO`. ✓

---

### B.24 ContainerModal (`frontend/src/features/containers/ContainerModal.jsx`)

**What the user can do:** View container details (type, vessel, voyage, parties, CusDec info) and tracking timeline grouped by day.

**AbortController:** Both detail and tracking fetches use `AbortController`, cancelled on each `popup` change. CONFIRMED.

**Subscription switch protection:** `open = !!popup && popup.subId === subId` — if the subscription switches while the modal is open, `popup.subId` no longer matches so the modal closes. CONFIRMED (`ContainerModal.jsx:79`).

**Copy container number:** `navigator.clipboard.writeText` with 1.5 s success feedback. Error is silently ignored. CONFIRMED.

**Accessibility:** Uses shared `Modal` component. Tab navigation with keyboard.

**Dates in Colombo:** Uses `formatHelpers.js`. ✓

---

### B.25 ComingSoon page (`frontend/src/pages/portal/ComingSoon.jsx`)

Renders an `EmptyState` with `Construction` icon and "under construction" message. Used for `/company/members` and `/company/payments`. No API calls, no actions.

---

## Section C — Shared Components, Contexts, Hooks and Lib Files

### C.1 `AuthContext.jsx` / `AuthContext.js` / `useAuth.js`

**`AuthContext.jsx`** (42 lines): `AuthProvider` wraps children with `AuthContext.Provider`. On mount, calls `GET /api/auth/me` via `refreshUser()`; sets `loading: false` after. Registers `setUnauthorizedHandler(() => setUser(null))` so the global 401 handler clears the in-memory user. `logout()` calls `POST /api/auth/logout` (best-effort) then sets `user(null)`.

**`AuthContext.js`** (3 lines): Just `export const AuthContext = createContext({})`. Two files exist for the same context — one `.jsx` (the provider), one `.js` (the context object). **Low (UI-15) — naming confusion risk.** The `.js` / `.jsx` split is intentional (exporting the context object from `.js` avoids circular imports) but is fragile.

**`useAuth.js`** (8 lines): `export function useAuth() { return useContext(AuthContext); }`.

### C.2 `lib/api.js` (81 lines)

Shared fetch client. Sends `credentials: 'include'` on every call. On non-2xx, parses the response body and throws an `Error` with `.status`, `.code`, `.field`. On 401 (non-exempt), calls `handleUnauthorized()` → `setUser(null)` → `window.location.assign('/login')`. Exempt paths: `/api/auth/me` and `/api/auth/login`. CONFIRMED safe — no CSRF token is sent (cookie is HttpOnly, relies on SameSite).

### C.3 `lib/colomboTime.js` (49 lines)

Provides `groupLabel(iso)`, `relativeTime(iso)`, `colomboDateTime(iso, withTime)`. All use `timeZone: 'Asia/Colombo'`. Used only in `NotificationsPage.jsx`. Not used in portal subscription/request date formatters (UI-4).

### C.4 `lib/useMediaQuery.js` (16 lines)

Standard `matchMedia` hook with event listener cleanup. Used by `FilterBar.jsx` (700px breakpoint) and `PortalLayout.jsx` (768px breakpoint). CONFIRMED correct.

### C.5 `lib/useNumericIdParam.js` (10 lines)

Returns `:id` route param as a positive integer or null. Used by `RequestDetailPage`, `MasterRequestDetailPage`, `MasterSubscriptionDetailPage`, `MasterPlanPickerPage`. Pages that receive null redirect to their list pages immediately. CONFIRMED correct.

### C.6 `lib/useDebounce.js` (10 lines)

Standard debounce hook with cleanup. Used in `CusDecWorkspacePage.jsx` for search/cusDecNumber/tin inputs.

### C.7 `utils/passwordPolicy.js` (14 lines)

Exports `PASSWORD_RULES` array and `checkPassword(value)`. Used in `LoginPage`, `SignupPage`, `MasterActivationPage`. **Not used** in `ProfilePage.SecurityCard` which re-implements the same logic locally (UI-18).

### C.8 `components/portal/PortalLayout.jsx` (394 lines)

Provides the full portal shell: sticky icon rail (desktop) or mobile top bar with hamburger; header with title/subtitle/actions/bell; scrollable `<main>` with `<Outlet>`. Manages: unread notification count (refetched on each navigation), photo version cache-buster, rail tooltip via `createPortal`, mobile menu with keyboard close (Esc, outside-click).

**Skip link:** `<a className="pl-skip" href="#main-content">` present and correctly visible on focus. CONFIRMED (`PortalLayout.jsx:226`).

**Dead Search button (UI-1 — High):** Both the desktop header search button (`PortalLayout.jsx:364`) and the mobile bar search button (`PortalLayout.jsx:238`) have `aria-label="Search"` but no `onClick` handler — clicking them does nothing. Users pressing the Search icon get no response.

```jsx
// PortalLayout.jsx:364 (desktop)
<button type="button" className="pl-iconbtn" aria-label="Search">
  <Search size={18} aria-hidden="true" />
</button>
// PortalLayout.jsx:238 (mobile)  
<button type="button" className="pl-iconbtn" aria-label="Search">
  <Search size={18} aria-hidden="true" />
</button>
```
CONFIRMED at both locations. **High (UI-1).**

**Rail tooltip:** Portaled to `document.body` via `createPortal`. Hidden at ≤860px breakpoint. Hides on route change. CONFIRMED.

**Mobile menu:** `mobileMenuOpen` toggle. Focus returns to trigger button on close via `useEffect`. CONFIRMED (`PortalLayout.jsx:138-143`).

**Header date:** `PortalLayout.jsx:67-69` local `formatDate` function uses `date.toLocaleDateString('en-GB', { weekday: 'long', day: 'numeric', month: 'long', year: 'numeric' })` without timezone. `now` captured once at mount via `useState(() => new Date())`. The date and greeting won't update if the user stays on the page past midnight. The header shows the browser's local date, not Colombo's. **Medium (UI-4, same family).**

### C.9 `components/portal/portalChrome.js` (33 lines)

`PortalChromeContext` with `setChrome`, `refreshUnread`, `photoVersion`, `bumpPhotoVersion`. `usePortalChrome(chrome)` registers a page's chrome on mount and clears on unmount. `usePortalData()` exposes shared layout signals to pages. CONFIRMED correct.

### C.10 `components/ui/Modal.jsx` (145 lines)

Full-featured modal via `createPortal`. Implements: focus trap (Tab/Shift-Tab), Esc close, body scroll lock, return focus to trigger element, `aria-modal="true"`, `aria-labelledby`, `aria-describedby`. Animated with `motion` and `AnimatePresence`. Respects `prefers-reduced-motion` via `useReducedMotion()`. CONFIRMED correct.

### C.11 `components/ui/Toast.jsx` (76 lines)

`ToastProvider` renders a stack (max 3 toasts) via `createPortal`. Auto-dismiss: 4 s for success, 6 s for error. Manual dismiss button. `aria-live="polite"` on the stack container. `role="status"` on each toast. CONFIRMED correct.

### C.12 `components/ui/Button.jsx` (27 lines)

Single button primitive. Variants: primary, secondary, ghost, danger. Sizes: sm, md. `type="button"` by default (prevents accidental form submission). Accepts `icon`, `iconRight` as component props; renders them with `aria-hidden="true"`. Spreads `...rest` so callers can pass `disabled`, `aria-*`, etc. CONFIRMED correct.

### C.13 `components/ui/DotPagination.jsx` (82 lines)

Dot-style pagination with Prev/Next arrows and a sliding dot window. `aria-label="Pagination"` on `<nav>`. Each dot has `aria-label="Page N"` and `aria-current="page"`. Screen-reader-only count range. `useReducedMotion` respected. CONFIRMED correct.

### C.14 `components/support/renderAnswer.jsx` (63 lines)

Custom HTML-to-React renderer for support content. Explicitly does NOT use `dangerouslySetInnerHTML`. Builds a lightweight node tree and maps to React elements. Drops unknown tags (including `<a>`), keeping text content. Allowed: `ul`, `ol`, `li`, `p`, `b`, `strong`, `i`, `em`, `br`. **CONFIRMED safe** from XSS.

### C.15 `features/cusdec/cusdecApi.js` (31 lines)

Thin wrappers around `apiGet`/`apiPost` for all CusDec and Container endpoints. Used by `CusDecWorkspacePage`, `SubscriptionPickerPage`, `CusDecModal`, `ContainersPage`. CONFIRMED correct endpoint mapping.

### C.16 `features/cusdec/useCusDecList.js` (71 lines)

Custom hook for the CusDec list. `reqIdRef` counter prevents stale responses. Returns `items`, `setItems`, `itemsSubId`, `totalCount`, `containersBlocked`, `loading`, `error`, `refetch`. **`containersBlocked` is dead** — no consumer reads it (see UI-11).

### C.17 `features/cusdec/errorMessages.js` (38 lines)

Gate error codes, user-visible messages for gate states and CusDec action conflicts. `isGateError(code)` checks membership in `GATE_CODES` Set. `gateBlockedInfo(code)` returns title/message. `cusDecErrorMessage(code)` returns action conflict messages. CONFIRMED correct.

### C.18 `features/cusdec/features.js` (9 lines)

Feature flags: `cusDecFeatures.containers = true`, `COMPLETE_REQUIRES_EXIT = true`. Used in `CusDecWorkspacePage` and `CusDecModal`. These are hard-coded booleans, not runtime-switchable. CONFIRMED.

### C.19 `features/cusdec/formatHelpers.js` (71 lines)

All formatters specify `timeZone: 'Asia/Colombo'` using static `Intl.DateTimeFormat` instances. `daysUntil` computes from `Date.now()` without timezone (days are coarse enough that this is fine). **CONFIRMED correct — CusDec/Container dates are all Colombo-aware.** ✓

### C.20 `components/dashboard/format.js` (61 lines)

`formatDate` and `formatDateTime` do **NOT** specify `timeZone: 'Asia/Colombo'`. Will render dates in the browser's local timezone. `formatWeekStart` also lacks timezone. These functions are used by `PriorityStream`, `SubscriptionQuota`, `WeeklyComparison`, `WorkspaceActivity`, and others. **Medium (UI-4).**

---

## Section D — Member vs Master Parity Table

| Feature | Member page | Company page | Difference | Classification |
|---------|------------|--------------|------------|----------------|
| Dashboard | `MemberDashboard` — activity, clearances, priority stream, subscription quota | `CompanyDashboard` — subscription overview, activity, clearances, priority stream, payment summary | Different widgets; Member has quota/expiry focus, Company has payment summary | **Intentional** |
| CusDecs | `SubscriptionPickerPage` → `CusDecWorkspacePage portal="member"` | `SubscriptionPickerPage` → `CusDecWorkspacePage portal="company"` | Same workspace; `portal` prop drives strip navigation base path | **Intentional** |
| Containers | `SubscriptionPickerPage feature="containers"` → `ContainersPage portal="member"` | `SubscriptionPickerPage feature="containers"` → `ContainersPage portal="company"` | Same page; `portal` prop | **Intentional** |
| Subscriptions | `SubscriptionsPage` — view own active subscriptions; can open CusDec/Containers | `MasterSubscriptionsPage` — manage all issued subscriptions; can deactivate; full filter suite | Master page has richer filters and deactivation action; Member page read-only | **Intentional** |
| Requests | `RequestsPage` — member's own requests; can cancel pending | `MasterRequestsPage` — all requests; approve/reject | Different roles in the workflow | **Intentional** |
| Request Detail | `RequestDetailPage` — view + cancel | `MasterRequestDetailPage` — view + reject + approve with plan picker | Different actions per role | **Intentional** |
| Plan picker | Not present | `MasterPlanPickerPage` | Master-only feature for assigning plans | **Intentional** |
| Members | Not present | `ComingSoon` | Stub | **Unclear — not yet implemented** |
| Payments | Not present | `ComingSoon` | Stub | **Unclear — not yet implemented** |
| Notifications | `NotificationsPage portal="member"` | `NotificationsPage portal="company"` | Same component, `portal` prop drives API URL | **Intentional** |
| Support | `SupportPage portal="member"` | `SupportPage portal="company"` | Same component, `portal` prop drives API URL | **Intentional** |
| Profile | `ProfilePage portal="member"` | `ProfilePage portal="company"` | Same component, `portal` prop drives base URL | **Intentional** |
| New request | `NewRequestPage` (member submits to company) | Via dashboard button → `MasterPlanPickerPage` (master creates for self) | Different flows for creating subscriptions | **Intentional** |

---

## Section E — Cross-Cutting Concerns

### E.1 Duplicated code

1. **`formatDate` local helpers** defined independently in `RequestsPage.jsx:25`, `RequestDetailPage.jsx:9`, `MasterRequestsPage.jsx:24`, `MasterSubscriptionsPage.jsx:26`, `MasterSubscriptionDetailPage.jsx:9`, `SubscriptionsPage.jsx:9`. All are identical `toLocaleDateString('en-GB', …)` calls without timezone. None import from `colomboTime.js` or `formatHelpers.js`. **Low (UI-18, see also UI-4).**

2. **`passwordIssues`** in `ProfilePage.jsx:17-24` duplicates the logic in `utils/passwordPolicy.js`. **Low (UI-18).**

3. **`StatusPill` component** defined separately in `CusDecCard.jsx:6` and `CusDecModal.jsx:50` with identical rendering logic. **Low.**

4. **`_moneyFmt` / `fmtCountry`** duplicated verbatim in `CusDecModal.jsx:18` and `ContainerModal.jsx:19` with an explicit comment in ContainerModal acknowledging the copy. The comment at `ContainerModal.jsx:19` says "same 2-decimal formatter CusDecModal.jsx _moneyFmt, copied here so CusDecModal is left untouched." **Low.**

5. **`CardShell` component** defined in `CusDecModal.jsx:306` and `ContainerModal.jsx:343` with slightly different props but equivalent structure. **Low.**

### E.2 Very large components

| File | Lines | Notes |
|------|-------|-------|
| `CusDecModal.jsx` | 947 | 7 internal sub-components (DetailsTab, TrackingTab, etc.) — large but each is distinct and not easily extractable without prop-drilling complexity |
| `CusDecWorkspacePage.jsx` | 805 | Complex state machine; multiple action handlers; animation logic — largest logical unit |
| `ContainersPage.jsx` | 698 | URL-sync logic and filter state management add bulk |
| `ContainerModal.jsx` | 575 | Similar to CusDecModal |
| `SignupPage.jsx` | 868 | 4 form steps in one file |

None of these large components is unreasonable for their feature scope; each has a single cohesive responsibility.

### E.3 Unused or unreachable code

1. **`containersBlocked` from `useCusDecList`** — returned at `useCusDecList.js:71` but never consumed by any caller. The workspace page reads `strip.containersBlocked` from the strip API response instead. CONFIRMED unreachable from any import site. **Medium (UI-11).**

2. **`/otp-verification` route** (`App.jsx:98`) — routes to a stub that renders "coming soon." The route is live and reachable but non-functional. **Medium (UI-2).**

3. **`/forgot-password` route** (`App.jsx:99`) — routes to a component that immediately redirects to `/login`. The route effectively doesn't exist. **Low (UI-13).**

4. **`GET /api/master/subscription-requests/pending`** — backend endpoint exists (`MasterController.cs:42`) but no frontend page calls it. The frontend achieves the same via `status=0` filter param on the general list endpoint. This was noted in the inventory (INV-4).

5. **`POST /api/auth/password-reset/verify-otp`** — backend endpoint exists (`AuthEndpoints.cs:132`) but no frontend page calls it. Noted in inventory (INV-3).

### E.4 `dangerouslySetInnerHTML` and other unsafe rendering

**No `dangerouslySetInnerHTML` exists anywhere in the frontend.** Searched `src/**/*.jsx` and `src/**/*.js` — the only hit is a comment in `renderAnswer.jsx` explicitly noting its absence.

`renderAnswer.jsx` safely renders HTML-like strings by building a node tree and mapping to React elements (see C.14). No other HTML injection patterns found. CONFIRMED safe.

### E.5 Browser storage use

**No `localStorage`, `sessionStorage`, or document cookie access in any frontend source file.** Session state is managed entirely via HttpOnly cookies set by the backend (`credentials: 'include'`). `AuthContext` holds the user object in React state only (in-memory, cleared on tab close). CONFIRMED.

### E.6 Accessibility

**Skip link:** Present in `PortalLayout.jsx:226`; visible on focus. ✓

**Focus management in modals:**
- `Modal.jsx` (shared): focus trap, Esc close, return focus — CONFIRMED correct. ✓
- `MasterPlanPickerPage.ConfirmDialog` (custom overlay): `role="dialog" aria-modal="true"` present but **no focus trap, no Esc handler, no return focus**. CONFIRMED gap. **Medium (UI-9).**

**Keyboard navigation in tab widgets:**
- `CusDecWorkspacePage` tab bar: `role="tablist"`, `role="tab"`, `aria-selected`, keyboard nav (ArrowLeft/Right/Home/End). CONFIRMED. ✓
- `CusDecModal` and `ContainerModal` tabs: same pattern. ✓
- `PlanCard.PlanRadioGroup`: `role="radiogroup"`, `role="radio"`, `aria-checked`, ArrowUp/Down/Left/Right navigation. ✓

**Form labels:** All major form inputs have associated `<label>` elements (either via `htmlFor/id` or implicit wrapping). `ProfilePage.SecurityCard` uses implicit wrapping `<label>…<input>` — valid but less explicit. CONFIRMED functional.

**`aria-invalid`:** Set on inputs in `LoginPage` and `SignupPage` where field-level errors exist. `ProfilePage.NotificationEmailCard` sets `aria-invalid={error ? 'true' : undefined}`. CONFIRMED.

**`aria-live` regions:**
- `LoadingOverlay` in LoginPage: `role="status" aria-live="polite"`. ✓
- Toast stack: `aria-live="polite" aria-atomic="false"`. ✓
- CusDecWorkspace result count: `aria-live="polite" aria-atomic="true"`. ✓
- ContainersPage count: `aria-live="polite" aria-atomic="true"`. ✓

**`aria-busy`:** Used on list containers during loading in CusDec workspace and Containers. ✓

**Mobile nav:** `aria-haspopup="true"`, `aria-expanded`, `aria-controls` on the mobile menu trigger. Focus returned to trigger on close. ✓

**Icon accessibility:** All Lucide icons rendered with `aria-hidden="true"`. Buttons that are icon-only have `aria-label`. Confirmed throughout. ✓

**Touch target size (SUSPECTED from CSS):** Rail nav items are 40×40 px (`.pl-rail__item`). Mobile bar buttons are `pl-iconbtn` — from CSS the size appears to be icon-sized without explicit min-height; likely ≥40px but not confirmed. CusDec card buttons are `size="sm"` via `ui-btn--sm` — height is set in `ui.css` (not read). SUSPECTED adequate for most targets.

**Contrast risks (SUSPECTED from CSS):** `--auth-muted` and `--muted` tokens are used for secondary text. Without knowing the exact hex values, contrast against the light backgrounds cannot be confirmed from CSS alone. SUSPECTED adequate given the design's light theme.

### E.7 Responsive rules (SUSPECTED — derived from CSS only, no browser observation)

Breakpoints found in CSS files:

| Breakpoint | Location | Behaviour |
|------------|----------|-----------|
| ≤520px | `AuthShell.css:374` | Auth shell left panel adjusts padding |
| ≤540px | `Signup.css:199` | Signup detail grid collapses to 1 column |
| ≤580px | `subscriptions.css:32` | Subscription grid collapses to 1 column |
| ≤599px | `modal.css:86`, `containers.css:560`, `cusdec.css:1878` | Modal full-screen; various layout adjustments |
| ≤680px | `dashboard.css:140` | Dashboard row collapses to 1 column |
| ≤700px | `cusdec.css:1863`, `FilterBar.jsx:27` | FilterBar switches to mobile layout |
| ≤760px | Various detail pages | Two-column layout collapses to 1 column |
| ≤768px | `PortalLayout.css:381`, `AuthShell.css:470` | Portal switches to mobile bar; auth shell adjustments |
| ≤860px | `PortalLayout.css:356` | Rail narrows; tooltips suppressed |
| ≤900px | `profile.css:10`, `subscriptions.css:31` | Profile and subscription grids adjust |
| ≤960px | `AuthShell.css:457` | Auth shell further adjustments |
| ≤1080px | `dashboard.css:139` | Dashboard row becomes 2 columns |

**320 px SUSPECTED:** `AuthShell.css` uses `flex: 1 1 520px` for left panel and `flex: 1 1 440px` for right panel. At 320 px both panels stack (flex-wrap). The right panel occupies full width at 320px minus horizontal padding. Functional but constrained.

**375 px SUSPECTED:** Same stacking behaviour. Right panel at full width; auth form at max 400px with side padding, so form would be ~350px — usable.

**768 px CONFIRMED in CSS:** Portal switches from icon rail to mobile top bar. Auth shell has explicit adjustments.

**1024 px:** Multiple breakpoints active across App.css/index.css for various layout grid changes.

**1440 px SUSPECTED:** No breakpoints at or above 1440px found — layout would be fully wide with the rail fixed at 56px and content in the scrollable main area.

**Portal at 320 px SUSPECTED:** With the portal in mobile bar mode (≤768px), the rail is replaced by a hamburger menu. The content area should use full width. CusDec workspace at 320px: FilterBar switches to mobile mode at ≤700px. The CusDec card rows (`cd-row`) likely stack vertically via CSS grid/flex at narrow widths (from `cusdec.css:1878-1901`). SUSPECTED adequate.

### E.8 Project UI rules compliance

| Rule | Status | Notes |
|------|--------|-------|
| Icons from lucide-react (not inline SVG) | **PARTIAL** | Lucide used throughout portals ✓; `LoginPage.jsx:513-521` and `SignupPage.jsx:464-473` use inline SVG checkmarks for success animations. `HarbourScene.jsx` is an animated scene SVG (different from icons). **Low (UI-14).** |
| `motion` for animation | ✓ CONFIRMED | `motion` from `motion/react` used in auth pages, CusDec workspace, modals, toast, portal layout animations |
| SVG assets in `src/assets/svg/` | ✓ CONFIRMED | `shipSvg from '../../../assets/svg/ship.svg'` in LoginPage; scene components in `components/scene/` import from `src/assets/svg/` |

---

## Findings

### UI-1 — High — Search button is non-functional dead UI — CONFIRMED

**Files:** `PortalLayout.jsx:238` (mobile bar), `PortalLayout.jsx:364` (desktop header)

Both Search buttons (`<button type="button" aria-label="Search">`) have no `onClick` handler. Users pressing the Search icon in the portal header get no response. The button is announced to screen readers as a button (via `aria-label="Search"`) but activating it does nothing.

```jsx
// PortalLayout.jsx:364 — no onClick
<button type="button" className="pl-iconbtn" aria-label="Search">
  <Search size={18} aria-hidden="true" />
</button>
```

---

### UI-2 — Medium — `/otp-verification` route is a non-functional stub — CONFIRMED

**File:** `OtpVerificationPage.jsx:3`

The route `/otp-verification` is live and registered in `App.jsx:98`. The component renders:
```jsx
<h2>Verify OTP</h2>
<p>OTP verification form — coming soon.</p>
```
No form, no API call, no navigation. The route comment in `App.jsx:96` says "transient; don't redirect mid-flow", suggesting it was intended to be a real page. Users who somehow land here (direct URL, bookmark) see a dead-end page.

---

### UI-3 — High — Terms and Conditions link is dead — CONFIRMED

**File:** `SignupPage.jsx:685`

```jsx
<a href="#" onClick={e => e.preventDefault()}>Terms and Conditions</a>
```

Users must check "I agree to the Terms and Conditions" to sign up, but clicking the "Terms and Conditions" link scrolls nowhere and navigates nowhere. Users cannot read the terms they are agreeing to. This is a legal and trust risk.

---

### UI-4 — Medium — Portal page date formatters do not specify `timeZone: 'Asia/Colombo'` — CONFIRMED

**Files:** `RequestsPage.jsx:25-27`, `RequestDetailPage.jsx:9-11`, `MasterRequestsPage.jsx:24-26`, `MasterSubscriptionsPage.jsx:26-28`, `MasterSubscriptionDetailPage.jsx:9-11`, `MasterSubscriptionDetailPage.jsx:14-18`, `SubscriptionsPage.jsx:9-11`, `dashboard/format.js:47-60`, `PortalLayout.jsx:67-69`

All of the above define local `formatDate` or `formatDateTime` helpers using `toLocaleDateString('en-GB', …)` or `toLocaleString('en-GB', …)` **without** `timeZone: 'Asia/Colombo'`. Dates will display in the browser's local timezone.

By contrast, `cusdec/formatHelpers.js` and `colomboTime.js` both correctly specify `timeZone: 'Asia/Colombo'` for all CusDec and notification dates.

Impact: for users outside Sri Lanka (remote access, support staff, test users), subscription expiry dates, request dates, subscription history timestamps, and the portal header date will show in the wrong timezone. For Sri Lankan users (UTC+5:30), the browser is in LKT so the displayed date will match Colombo — but the inconsistency creates a maintenance risk.

---

### UI-5 — Low — Post-approve expiry date in MasterRequestDetailPage shows null until background fetch resolves — CONFIRMED

**File:** `MasterRequestDetailPage.jsx:137-141`

```jsx
const success = { subscriptionId: result.memberSubscriptionId, number: result.number, expiryDate: null };
setApproveSuccess(success);
apiGet(`/api/master/subscriptions/${result.memberSubscriptionId}`)
  .then((sub) => setApproveSuccess((s) => s ? { ...s, expiryDate: sub.expiryDate } : s))
  .catch(() => {});
```

The success panel renders immediately with `expiryDate: null`, showing no expiry date until the second GET completes. If the second call fails (silently ignored), the master never sees an expiry date. The panel renders:
```jsx
{approveSuccess.expiryDate && (
  <> Expires <strong>{formatDate(approveSuccess.expiryDate)}</strong>.</>
)}
```

---

### UI-6 — Medium — Filter state not persisted in URL for three list pages — CONFIRMED

**Files:** `RequestsPage.jsx:32-39`, `MasterRequestsPage.jsx:37-44`, `MasterSubscriptionsPage.jsx:39-46`

All three pages store filters and page number in React local state only. Refreshing the page or using browser Back/Forward resets all filters. By contrast, `CusDecWorkspacePage` and `ContainersPage` persist their filter/pagination state in URL search params correctly.

---

### UI-7 — Medium — `ConfirmDialog` in MasterPlanPickerPage lacks focus trap, Esc handler, return focus — CONFIRMED

**File:** `MasterPlanPickerPage.jsx:28-42`

```jsx
function ConfirmDialog({ plan, onConfirm, onCancel }) {
  return (
    <div className="mpp-overlay" role="dialog" aria-modal="true">
      <div className="mpp-dialog">
```

Has `role="dialog" aria-modal="true"` but: (a) no focus is moved into the dialog on open, (b) Tab key exits the overlay into the page behind, (c) Esc key does not close it, (d) no `aria-labelledby` to announce the dialog title. The shared `Modal` component (`components/ui/Modal.jsx`) implements all of these. **Medium (UI-7, re-numbered from above).**

---

### UI-8 — Medium — Payment flow in MasterPlanPickerPage is an unimplemented stub — CONFIRMED

**File:** `MasterPlanPickerPage.jsx:88-92` (`ConfirmationScreen`)

```jsx
<p className="mpp-payment-stub">
  {isFree
    ? 'This is a free plan. No payment required.'
    : 'Online payment is not yet available. Please contact your administrator to arrange payment.'}
</p>
```

The confirmation screen shows a "Payment" card with hardcoded stub text for paid plans. No payment collection occurs; the subscription is immediately activated. This is intentional deferral but a user selecting a paid plan cannot pay online.

---

### UI-9 — Medium — `useCusDecList` returns `containersBlocked` that is never consumed — CONFIRMED

**File:** `useCusDecList.js:71`

```js
return { items, setItems, itemsSubId, totalCount, containersBlocked, loading, error, refetch: load };
```

`CusDecWorkspacePage.jsx:231-241` destructures the hook but does not include `containersBlocked`:
```js
const {
  items, setItems, itemsSubId, totalCount,
  loading: listLoading, error: listError, refetch: refetchList,
} = useCusDecList(…);
```

The workspace page reads `strip?.containersBlocked` from the strip API response instead. The returned `containersBlocked` from `useCusDecList` is dead code.

---

### UI-10 — Low — `AuthContext.js` and `AuthContext.jsx` create a confusing dual-file context pattern — CONFIRMED

**Files:** `contexts/AuthContext.js` (3 lines), `contexts/AuthContext.jsx` (42 lines)

`AuthContext.js` exports only the `createContext` object; `AuthContext.jsx` exports `AuthProvider`. Imports across the app use `AuthContext.jsx` for the provider and `AuthContext.js` for the context object. The `.js`/`.jsx` split is non-obvious and could cause "wrong file" import errors during maintenance.

---

### UI-11 — Low — `ForgotPasswordPage` is a redirect shim, not a page — CONFIRMED

**File:** `ForgotPasswordPage.jsx:3-5`

```jsx
export default function ForgotPasswordPage() {
  return <Navigate to="/login" replace />;
}
```

The route `/forgot-password` exists in `App.jsx:99` and is imported. It immediately redirects to `/login`. If a user bookmarks `/forgot-password`, they'll be redirected. No functional bug but dead route.

---

### UI-12 — Low — Duplicate `formatDate`/`formatDateTime` helpers across portal pages miss Colombo timezone — CONFIRMED (see UI-4 above)

Six portal pages define their own `formatDate` function without timezone. This is both a code duplication finding and the root cause of UI-4.

---

### UI-13 — Low — Inline SVG icons in auth success animations violate the project icon convention — CONFIRMED

**Files:** `LoginPage.jsx:513-521`, `SignupPage.jsx:464-473`

Animated checkmark SVGs are inline JSX instead of using `lucide-react` icons or importing from `src/assets/svg/`. The project convention specifies icons from a React icon library. `aria-hidden="true"` is present on both. These are specifically animated (`auth-success-check` CSS class for the draw animation), which may explain the choice of inline SVG (Lucide's `Check` icon wouldn't have the draw animation). No functional impact.

---

### UI-14 — Low — `ProfilePage.SecurityCard` duplicates password validation logic from `passwordPolicy.js` — CONFIRMED

**Files:** `ProfilePage.jsx:17-24` vs `utils/passwordPolicy.js:1-8`

`passwordIssues()` in ProfilePage re-implements the same 5 rules as `PASSWORD_RULES` in passwordPolicy.js but returns an array of issue strings rather than a checks object. If the password policy changes in `passwordPolicy.js`, the profile page won't get the update.

---

## Coverage Table

| File | Lines | Read | Reason if not full |
|------|-------|------|-------------------|
| `frontend/src/App.jsx` | 152 | Full | |
| `frontend/src/contexts/AuthContext.jsx` | 42 | Full | |
| `frontend/src/contexts/AuthContext.js` | 3 | Full | |
| `frontend/src/contexts/useAuth.js` | 8 | Full | |
| `frontend/src/lib/api.js` | 81 | Full | |
| `frontend/src/lib/colomboTime.js` | 49 | Full | |
| `frontend/src/lib/useMediaQuery.js` | 16 | Full | |
| `frontend/src/lib/useNumericIdParam.js` | 10 | Full | |
| `frontend/src/lib/useDebounce.js` | 10 | Full | |
| `frontend/src/utils/passwordPolicy.js` | 14 | Full | |
| `frontend/src/pages/auth/Login/LoginPage.jsx` | 541 | Full | |
| `frontend/src/pages/auth/Signup/SignupPage.jsx` | 868 | Full | |
| `frontend/src/pages/auth/MasterActivation/MasterActivationPage.jsx` | 345 | Full | |
| `frontend/src/pages/auth/HarbourScene.jsx` | 91 | Full | |
| `frontend/src/pages/auth/AuthShell.jsx` | 32 | Full | |
| `frontend/src/pages/auth/OtpVerification/OtpVerificationPage.jsx` | 14 | Full | |
| `frontend/src/pages/auth/ForgotPassword/ForgotPasswordPage.jsx` | 5 | Full | |
| `frontend/src/pages/portal/ComingSoon.jsx` | 16 | Full | |
| `frontend/src/pages/member/MemberDashboard.jsx` | 46 | Full | |
| `frontend/src/pages/company/CompanyDashboard.jsx` | 118 | Full | |
| `frontend/src/pages/member/subscriptions/SubscriptionsPage.jsx` | 144 | Full | |
| `frontend/src/pages/member/requests/RequestsPage.jsx` | 205 | Full | |
| `frontend/src/pages/member/requests/NewRequestPage.jsx` | 211 | Full | |
| `frontend/src/pages/member/requests/RequestDetailPage.jsx` | 175 | Full | |
| `frontend/src/pages/member/notifications/NotificationsPage.jsx` | 159 | Full | |
| `frontend/src/pages/member/support/SupportPage.jsx` | 202 | Full | |
| `frontend/src/pages/member/profile/ProfilePage.jsx` | 334 | Full | |
| `frontend/src/pages/company/requests/MasterRequestsPage.jsx` | 251 | Full | |
| `frontend/src/pages/company/requests/MasterRequestDetailPage.jsx` | 412 | Full | |
| `frontend/src/pages/company/requests/MasterPlanPickerPage.jsx` | 245 | Full | |
| `frontend/src/pages/company/requests/PlanCard.jsx` | 135 | Full | |
| `frontend/src/pages/company/subscriptions/MasterSubscriptionsPage.jsx` | 257 | Full | |
| `frontend/src/pages/company/subscriptions/MasterSubscriptionDetailPage.jsx` | 234 | Full | |
| `frontend/src/features/cusdec/CusDecWorkspacePage.jsx` | 805 | Full | |
| `frontend/src/features/cusdec/CusDecModal.jsx` | 947 | Full | |
| `frontend/src/features/cusdec/CusDecCard.jsx` | 274 | Full | |
| `frontend/src/features/cusdec/FilterBar.jsx` | 315 | Full | |
| `frontend/src/features/cusdec/SubscriptionPickerPage.jsx` | 172 | Full | |
| `frontend/src/features/cusdec/SubscriptionStrip.jsx` | 91 | Full | |
| `frontend/src/features/cusdec/DisclaimDialog.jsx` | 45 | Full | |
| `frontend/src/features/cusdec/cusdecApi.js` | 31 | Full | |
| `frontend/src/features/cusdec/useCusDecList.js` | 71 | Full | |
| `frontend/src/features/cusdec/errorMessages.js` | 38 | Full | |
| `frontend/src/features/cusdec/features.js` | 9 | Full | |
| `frontend/src/features/cusdec/formatHelpers.js` | 71 | Full | |
| `frontend/src/features/containers/ContainersPage.jsx` | 698 | Full | |
| `frontend/src/features/containers/ContainerModal.jsx` | 575 | Full | |
| `frontend/src/features/containers/containersApi.js` | 10 | Full | |
| `frontend/src/components/portal/PortalLayout.jsx` | 394 | Full | |
| `frontend/src/components/portal/portalChrome.js` | 33 | Full | |
| `frontend/src/components/ui/Modal.jsx` | 145 | Full | |
| `frontend/src/components/ui/Toast.jsx` | 76 | Full | |
| `frontend/src/components/ui/Button.jsx` | 27 | Full | |
| `frontend/src/components/ui/DotPagination.jsx` | 82 | Full | |
| `frontend/src/components/ui/index.js` | 12 | Full | |
| `frontend/src/components/support/renderAnswer.jsx` | 63 | Full | |
| `frontend/src/components/dashboard/format.js` | 61 | Full | |
| `frontend/src/pages/auth/AuthShell.css` | 508 | Partial (first 120 lines) | Responsive breakpoints captured |
| `frontend/src/components/portal/PortalLayout.css` | 386 | Partial (first 120 lines) | Responsive breakpoints captured |
| `frontend/src/features/cusdec/cusdec.css` | 1904 | Not read (breakpoints captured via grep) | Grep captured all @media rules |
| `frontend/src/features/containers/containers.css` | 591 | Not read (breakpoints captured via grep) | Grep captured all @media rules |
| `frontend/src/components/dashboard/dashboard.css` | 297 | Not read (breakpoints captured via grep) | |
| `frontend/src/pages/company/requests/planUtils.js` | ~20 | Not read | Used by PlanCard/MasterPlanPickerPage for formatAmount/formatDuration; not in audit scope for distinct findings |
| All remaining dashboard widget components (10 files) | ~600 total | Not read | Support sections B.6/B.7; no additional findings expected |
| All remaining CSS files (~25 files) | ~2500 total | Not read (breakpoints captured via grep) | Responsive analysis completed via grep |

---

*End of 03-frontend.md. Part 3 of 6 complete.*
