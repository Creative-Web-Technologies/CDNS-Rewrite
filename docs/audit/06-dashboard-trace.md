# 06 — Dashboard Data-Flow Trace

> Read-only audit. Branch: `feature/QA-Testing`. HEAD: `4792955 Feature/othersections (#37)`. Uncommitted changes: none (`?? docs/audit/`).

---

## PART 0 — Starting Point

| Item | Value |
|---|---|
| Branch | `feature/QA-Testing` |
| HEAD | `4792955 Feature/othersections (#37)` |
| Uncommitted changes | `docs/audit/` directory (untracked only) |

**Other branches with dashboard changes NOT in HEAD**

Commit `d87d7e7 feat(admin): add admin portal` is ahead of HEAD (on branch `admin` / `remotes/origin/admin`) and touches **all** dashboard backend and frontend files:

- `backend/src/Cdns.Api/Controllers/DashboardController.cs` ← NEW file (replaces the two portal controllers)
- `backend/src/Cdns.Application/Dashboard/DashboardDtos.cs` ← NEW alternative DTO file
- `frontend/src/components/dashboard/Banner.jsx`, `StatusCard.jsx`, `WorkspaceActivity.jsx`, `PaymentSummaryCard.jsx`, `PerformanceAnnually.jsx`, `PriorityStream.jsx`, `WeeklyComparison.jsx`, `SubscriptionQuota.jsx`, `TotalClearances.jsx`, `Skeleton.jsx`, `DashboardError.jsx`, `format.js`, `useDashboardSummary.js`, `dashboard.css`, `index.js`, `SectionLabel.jsx`
- `frontend/src/pages/admin/AdminDashboardPage.jsx` ← NEW file

That commit **deletes** `DashboardCalculator.cs`, `MemberDashboardService.cs`, `CompanyDashboardService.cs`, `DashboardSupport.cs`, `IMemberDashboardService.cs`, `ICompanyDashboardService.cs`, and `DashboardModels.cs`. Everything in this report reflects what is in **HEAD only** — the `admin` branch represents a parallel rewrite not yet merged.

CONFIRMED: `git log HEAD..d87d7e7 --name-only` (run during audit).

---

## PART 1 — Element Inventory

Both dashboards are served by a **single API call each** (`GET /api/member/dashboard-summary` and `GET /api/company/dashboard-summary`). All elements below derive from that one response object.

### Member Dashboard (`/member/dashboard`)

| Element | Type | Data-driven? | Shared with Company? |
|---|---|---|---|
| Banner: "Track your declarations…" | Hero panel with animated harbour scene | Static text only | Different copy, same `Banner` component |
| Greeting ("Good morning, {firstName}") | Header, `PortalLayout` | Yes — user name from session claim | Yes, same logic |
| Date line (e.g. "TUESDAY, 2 DECEMBER 2026") | Header | Yes — `new Date()` at shell mount | Yes, same logic |
| **WorkspaceActivity > PerformanceAnnually** | Bar chart, 12 monthly bars | Yes — `summary.monthlyCompleted` | Yes, same component |
| **WorkspaceActivity > WeeklyComparison** | Area chart, 4 weekly windows | Yes — `summary.weekly`, `summary.weeklyAverage` | Yes, same component |
| **WorkspaceActivity > StatusCard** | 3 status rows | Yes — `summary.cusDecs` | Yes, same component |
| **TotalClearances** | Avg hours + exited count | Yes — `summary.clearances` | Yes, same component |
| **PriorityStream** | Notification list (up to 5) | Yes — `summary.recentNotifications` | Yes, same component; link target differs (`/member/notifications` vs `/company/notifications`) |
| **SubscriptionQuota** (member-only) | Pending/Active/Expired tiles + nearest expiry | Yes — `summary.subscriptions`, `summary.nearestExpiry` | No — CompanyDashboard uses `SubscriptionStatusWidget` instead |
| Bell dot (unread count) | Header icon indicator | Yes — separate `GET /api/member/notifications/unread-count` | Yes, same mechanism |

### Company (Master) Dashboard (`/company/dashboard`)

| Element | Type | Data-driven? | Shared with Member? |
|---|---|---|---|
| Banner: "Monitor declarations…" | Hero panel | Static text | Different copy, same `Banner` component |
| Greeting | Header | Yes — user name from session | Yes |
| Date line | Header | Yes | Yes |
| **SubscriptionStatusWidget** (company-only) | Pending/Active/Expired `StatTile`s, linkable | Yes — `summary.subscriptions` | No — Member has `SubscriptionQuota` |
| **WorkspaceActivity > PerformanceAnnually** | Bar chart | Yes — `summary.monthlyCompleted` | Yes, same component |
| **WorkspaceActivity > WeeklyComparison** | Area chart | Yes — `summary.weekly`, `summary.weeklyAverage` | Yes, same component |
| **WorkspaceActivity > StatusCard** | 3 status rows | Yes — `summary.cusDecs` | Yes, same component |
| **TotalClearances** | Avg hours + exited count | Yes — `summary.clearances` | Yes, same component |
| **PriorityStream** | Notification list (up to 5) | Yes — `summary.recentNotifications` | Yes, same component |
| **PaymentSummaryCard** (company-only) | Total CIF / Tax / Inspection (LKR) | Yes — `summary.paymentSummary` | No — absent from Member dashboard |
| Bell dot | Header icon | Yes — separate `GET /api/company/notifications/unread-count` | Yes, same mechanism |
| Inline error banner (createError) | Alert text | Yes — triggered by failed `POST /api/master/subscription-requests` | No — Member has no inline action here |

---

## PART 2 — Load Flow

### Member Dashboard

```
Route:  /member/dashboard
Page:   MemberDashboard.jsx  (MemberDashboard.jsx:13)

On mount (useEffect in useDashboardSummary.js:19):
  GET /api/member/dashboard-summary
    Controller: MemberController.GetDashboardSummary()  (MemberController.cs:28-30)
    Auth policy: "MemberOnly" = RequireClaim("MemberType", "Member")  (Program.cs:39)
    Service: MemberDashboardService.GetSummaryAsync()  (MemberDashboardService.cs:34)
      ↳ _currentUser.MemberId from NameIdentifier claim  (CurrentUser.cs:30-38)
      ↳ _clock.Now() / _clock.StartOfToday()  (ColomboBusinessClock.cs:14-25)
      Query 1: SELECT member_subscriptions WHERE member_id = $memberId
               → List<SubscriptionView(StatusEnum, ExpiryDate)>
      Query 2: SELECT subscription_requests WHERE member_id = $memberId AND is_deleted != true
               → List<int> (status enums)
      Query 3: SELECT member_subscriptions WHERE member_id = $memberId
               AND status=1 AND expiry_date >= today AND company.status=Active AND !company.is_deleted
               INCLUDE Company
               → List<MemberSubscription>  (via SubscriptionUsability.UsableExpression)
               Then in-memory: for each row → _keyService.Verify(s)  (HMAC gate, B02)
               → usableSubs: List<MemberSubscription>
      Query 4: SELECT cus_decs (+ correlated CusDecStatuses) WHERE declarant_tin LIKE $declKey OR consignee_tin LIKE $consKey
               (TIN match uses Substring(0,9))
               → rows: List<anonymous{CusDecId,OfficeCode,RegistrationDate,Statuses[]}>
      Query 5: SELECT cus_dec_status_mappings (all)  [AsycudaStatusResolver.LoadAsync]
               → in-memory resolver
      Calculations (DashboardCalculator, in-memory):
               CountCusDecs, MonthlyCompleted, Weekly, WeeklyAverage, Clearances, SubscriptionCounts
      Query 6: SELECT member_notifications WHERE member_id=$memberId AND !is_deleted
               ORDER BY notification_date_time DESC TAKE 5
               → List<DashboardNotification>
    Returns: MemberDashboardSummary (camelCased by System.Text.Json)
```

Separate on every navigation:
```
  GET /api/member/notifications/unread-count  (PortalLayout.jsx:95)
    → db.MemberNotifications.Count(member_id=$me AND !is_deleted AND !is_seen)
```

**Refetch:** `useDashboardSummary` fetches once on mount via `useEffect([load])`. `load` is wrapped in `useCallback([url])` so it is stable — it will not automatically re-fetch on window focus, timer, subscription change or navigation. The only re-fetch is `reload()` passed to `DashboardError` for the retry button (MemberDashboard.jsx:32).

**No client-side caching.** `useDashboardSummary` holds data in React state only.

**Loading state:** `status === 'loading'` → skeleton placeholders in each widget.  
**Error state:** `status === 'error'` → entire widget area replaced by `DashboardError` with retry button. If the fetch fails, nothing is shown except the banner and the error card.  
**Partial failure:** impossible — all data comes from one request. Either the whole summary loads or nothing does.

**Identity:** `_currentUser.MemberId` reads the `NameIdentifier` claim from the session cookie — there is no URL parameter, so a member cannot request another member's data.

### Company Dashboard

```
Route:  /company/dashboard
Page:   CompanyDashboard.jsx  (CompanyDashboard.jsx:49)

On mount:
  GET /api/company/dashboard-summary
    Controller: CompanyController.GetDashboardSummary()  (CompanyController.cs:19-21)
    Auth policy: "MasterOnly" = RequireClaim("MemberType", "CompanyMasterMember")  (Program.cs:40)
    Service: CompanyDashboardService.GetSummaryAsync()  (CompanyDashboardService.cs:34)
      ↳ masterId = _currentUser.MemberId
      Query 1: SELECT company_member_mappings JOIN companies WHERE member_id=$masterId AND !is_deleted
               → List<{CompanyId, TinNumber}>  (companyIds, companyKeys)
      Query 2: SELECT member_subscriptions WHERE company_id IN $companyIds
               → List<SubscriptionView>
      Query 3: SELECT subscription_requests WHERE company_id IN $companyIds
               AND member_id != $masterId AND is_deleted != true
               → List<int> (status enums)  [Pending excludes the master's own requests]
      Query 4: SELECT member_subscriptions WHERE company_id IN $companyIds
               AND status=1 AND expiry_date >= today AND company.status=Active AND !company.is_deleted
               INCLUDE Company
               → usableSubs, then HMAC verify in-memory
      Query 5: correlated cus_decs + cus_dec_statuses (same as Member, different scope)
      Query 6: SELECT cus_dec_status_mappings
      Calculations: same DashboardCalculator calls
      Query 7: SELECT member_notifications WHERE member_id=$masterId AND !is_deleted
               ORDER BY notification_date_time DESC TAKE 5
      Query 8: SELECT cus_dec_payment_summaries
               WHERE (declarant_tin_number[:9] IN $companyKeys)
                  OR (consignee_tin_number[:9] IN $companyKeys)
               GROUP BY 1 → SUM(total_cif), SUM(total_tax_paid), SUM(inspection_recoveries)
    Returns: CompanyDashboardSummary
```

Refetch and caching: same as Member — once on mount, retry button only.

**Identity:** `masterId = _currentUser.MemberId` → scoped to `company_member_mappings WHERE member_id=$masterId`. No URL parameter.

---

## PART 3 — Element-by-Element Analysis

---

### 3.1 — Banner

**a. SHOWS:** Static decorative panel. Member copy: "Track your declarations, subscriptions and clearances across every company you work with." Company copy: "Monitor declarations, subscriptions and payments across every company you administer." Eyebrow: "Workspace command center". Title: "Everything important, in one clear view." — CONFIRMED (MemberDashboard.jsx:29, CompanyDashboard.jsx:88, Banner.jsx:21-25).

**b–g:** Pure static/decorative. No data, no scope, no calculation, no DB query. Not tested.

---

### 3.2 — Greeting & Date

**a. SHOWS:** "Good morning / afternoon / evening, {firstName}" based on `new Date()` hour at shell-mount time (PortalLayout.jsx:189, 191, greetingFor function). Date: "TUESDAY, 2 DECEMBER 2026" (en-GB weekday+day+month+year, uppercased). Both captured once at shell mount — `const [now] = useState(() => new Date())`.

**b–g:** No backend data. User first name from `AuthContext` (session /me endpoint, not the dashboard endpoint). Not dashboard-tested.

---

### 3.3 — PerformanceAnnually (WorkspaceActivity)

**a. SHOWS:** Eyebrow "Activity", title "Performance annually". 12-bar chart, one bar per month (single letter: J/F/M/A/M/J/J/A/S/O/N/D). Caption: "Total this year: N". Empty state if total == 0.

**b. SCOPE (Member):** All CusDecs reachable from the member's usable subscriptions (status=Activate, expiry >= today Colombo, company Active and !deleted, HMAC passes). Matched by first-9-chars of declarant_tin_number (Declarant subscriptions) or consignee_tin_number (Consignee subscriptions). Acknowledgement-Only subscriptions are included if they pass the usability gate — the plan type is not filtered here. Duplicates: a CusDec matching both declarant and consignee keys from two different subscriptions is loaded twice in the SQL result if it matches both branches of the OR clause — INFERRED because the query uses OR and no DISTINCT is applied; `rows` could contain duplicates. See Part 7 Observations.

**b. SCOPE (Company):** All CusDecs reachable from usable subscriptions under any company the master administers (`company_member_mappings WHERE member_id=$masterId`).

**c. CALCULATION:**
```csharp
// DashboardCalculator.MonthlyCompleted (DashboardCalculator.cs:62-80):
var counts = new int[12];
foreach (var c in cusDecs)
{
    if (!IsExited(c)) continue;         // skip non-exited
    var exitAt = ExitMoment(c);         // the timestamp of the latest event (highest seq)
    if (exitAt is { } at)
    {
        var local = SriLankaTime.ToColombo(at);  // convert UTC → Colombo
        if (local.Year == year)                  // current Colombo year only
            counts[local.Month - 1]++;
    }
}
return Enumerable.Range(1, 12)
    .Select(m => new MonthlyCompletedPoint(m, counts[m - 1]))
    .ToList();
```
Steps: filter to exited CusDecs, take the exit timestamp (latest status event's `.At`), convert UTC to Asia/Colombo, bucket by month of the current Colombo year. Always returns 12 points, months with zero return count=0. No rounding. Null `exitAt` → skipped. Week start: not applicable (monthly). Time zone: Asia/Colombo (UTC+05:30 no DST).

**d. STATUS RULES:** "Exited" = current status == "Totally exited" (case-insensitive). Current status = last event ordered by `Sequence` (ascending, nulls→int.MinValue), tie-break by `At` (ascending, nulls→DateTime.MinValue), take `.LastOrDefault()`. **NOTE:** `IsHidden` is NOT applied in `DashboardCalculator.CurrentStatus` — all events (including hidden-mapped ones) contribute to ordering. This is a divergence from `CusDecService.ResolveCurrentStatus` which filters out `IsHidden` rows before picking the latest.

**e. BACKEND TO SCREEN:**
- DTO: `IReadOnlyList<MonthlyCompletedPoint>` serialised as `monthlyCompleted`
- Frontend: `PerformanceAnnually` receives `data={summary?.monthlyCompleted}` (WorkspaceActivity.jsx:13)
- Transformation: `months.reduce((sum,m) => sum + (m.count ?? 0), 0)` for total; `m.month` passed to `monthInitial(m.month)` returning single char (format.js:15)
- Unused DTO fields: none — `m.month` and `m.count` both consumed

**f. EDGE CASES:**
- No usable subscriptions → `scopes` empty → `LoadVisibleCusDecsAsync` returns `[]` → all 12 months = 0 → EmptyState shown
- No data in current year → 12 zeros → EmptyState shown (total==0 check at PerformanceAnnually.jsx:17)
- Very large value: `formatNumber` uses `Intl.NumberFormat('en-LK')` — formats with commas; aria-label mentions total
- First week of January: year is Colombo local year — a declaration exiting on 31 Dec 2026 23:30 UTC = 1 Jan 2027 05:00 Colombo → counted in 2027, not 2026 bar chart

**g. PERFORMANCE:** Calculated in backend memory. Status mappings table loaded once per request. The main CusDec load is one SQL query with a correlated subquery per row (`Statuses = db.CusDecStatuses.Where(...).ToList()` inside a `.Select()` projected via LINQ — INFERRED this is a client-side evaluation loop or EF N+1; the status rows are fetched per CusDec inside the Select projection using `.ToList()` on the inner query. This is a classic EF N+1: one query per CusDec to fetch its statuses). Grows linearly with number of visible CusDecs. CONFIRMED: DashboardSupport.cs:55-60 — the statuses are fetched using `db.CusDecStatuses.Where(s => s.CusDecId == c.CusDecId).ToList()` inside the `.Select()` LINQ; EF Core will generate a subquery or loop per row.

---

### 3.4 — WeeklyComparison (WorkspaceActivity)

**a. SHOWS:** Eyebrow "Efficiency", title "Weekly comparison". Area chart, 4 data points, x-axis = week-start dates (e.g. "09 Nov"). Dashed reference line at weekly average. Legend: "Registered" / "Average (N)". Empty state if no week has any registrations.

**b. SCOPE:** Same visible CusDec set as 3.3. Uses `c.RegisteredAt` = `registration_date` column of `cus_decs` table.

**c. CALCULATION:**
```csharp
// DashboardCalculator.Weekly (DashboardCalculator.cs:86-103):
var registeredDays = cusDecs
    .Where(c => c.RegisteredAt is not null)
    .Select(c => DateOnly.FromDateTime(SriLankaTime.ToColombo(c.RegisteredAt!.Value)))
    .ToList();

for (var k = weeks - 1; k >= 0; k--)
{
    var weekStart = today.AddDays(-6 - 7 * k);  // 7-day windows, oldest first
    var weekEnd   = weekStart.AddDays(6);        // inclusive end
    var count     = registeredDays.Count(d => d >= weekStart && d <= weekEnd);
    points.Add(new WeeklyPoint(weekStart, count));
}

// WeeklyAverage (DashboardCalculator.cs:105-109):
Math.Round(values.Average(), 2)  // average of the 4 window counts, rounded to 2dp
```
Steps: convert `registration_date` (UTC) to Colombo local date; count how many fall in each rolling 7-day window, oldest-first, ending at "today" (Colombo midnight). Window 4 = today-6 to today; Window 3 = today-13 to today-7; etc. CusDecs with null `registration_date` are excluded. No week start alignment (not calendar weeks; pure 7-day rolling). Average divides by exactly 4 (even if some windows are zero). Zero-window count is included in average.

**d. STATUS RULES:** Not applicable — weekly counts registrations regardless of status.

**e. BACKEND TO SCREEN:**
- DTO: `IReadOnlyList<WeeklyPoint>(WeekStart, Registered)` → `weekly`; `double WeeklyAverage` → `weeklyAverage`
- Frontend: `WeeklyComparison` receives `data={summary?.weekly}` and `average={summary?.weeklyAverage}` (WorkspaceActivity.jsx:14)
- `w.weekStart` → `formatWeekStart(w.weekStart)` → `new Date(dateStr).toLocaleDateString('en-GB', {day:'2-digit',month:'short'})` (format.js:41)
- `w.registered ?? 0` for the chart data point
- **NOTE:** `weeklyAverage` is `Math.Round(..., 2)` from backend, displayed as-is (e.g. "0.75")

**f. EDGE CASES:**
- No registrations in 4 weeks: `hasData` = false → EmptyState
- First week of January: a CusDec registered on 31 Dec 2026 23:30 UTC = 1 Jan 2027 Colombo → counted in the Jan window, not Dec. Rolling windows are unaffected by calendar boundaries — they are date arithmetic from `today`.
- Large value: no cap; displayed as integer

**g. PERFORMANCE:** Pure in-memory loop over the visible CusDec list. No extra DB query. Same N+1 concern as 3.3 applies (status loading is irrelevant here, but the CusDec+status fetch is shared).

---

### 3.5 — StatusCard (WorkspaceActivity)

**a. SHOWS:** Eyebrow "Status", title "Declaration status". Three rows: Processing (blue pill "In progress"), Exited (green pill "Completed"), Cancelled (grey pill "Cancelled"). Numbers formatted with `Intl.NumberFormat('en-LK')`.

**b. SCOPE:** Same visible CusDec set.

**c. CALCULATION:**
```csharp
// DashboardCalculator.CountCusDecs (DashboardCalculator.cs:46-56):
int total = 0, exited = 0, cancelled = 0;
foreach (var c in cusDecs)
{
    total++;
    if (IsExited(c)) exited++;
    else if (IsCancelled(c)) cancelled++;
}
return new CusDecCounts(total, total - exited - cancelled, exited, cancelled);
```
"Processing" = total minus exited minus cancelled. The three buckets always sum to total. A declaration cannot be in two buckets: `IsExited` is checked first; only if false is `IsCancelled` checked.

**d. STATUS RULES:** CurrentStatus computed by `DashboardCalculator.CurrentStatus` = last event ordered by Sequence (asc, nulls=int.MinValue) then At (asc, nulls=DateTime.MinValue); take `LastOrDefault()`. IsHidden NOT applied (see Part 4 Consistency). "Totally exited" (case-insensitive) = Exited. "Cancelled" (case-insensitive) = Cancelled. Everything else = Processing (including no events).

**e. BACKEND TO SCREEN:**
- DTO: `CusDecCounts(Total, Processing, Exited, Cancelled)` → `cusDecs`
- Frontend: `StatusCard` receives `counts={summary?.cusDecs}` (WorkspaceActivity.jsx:15)
- `c.processing ?? 0`, `c.exited ?? 0`, `c.cancelled ?? 0` — `c.total` is **not read** by the UI
- `formatNumber(r.value)` formats with Intl commas

**f. EDGE CASES:**
- No visible CusDecs → all three = 0; displayed as zeroes (no empty state — the card always renders with values)
- No events → current status = null → counted as Processing

**g. PERFORMANCE:** In-memory loop. No extra DB query.

---

### 3.6 — TotalClearances

**a. SHOWS:** Eyebrow "Clearances", title "Total clearances". Headline: average clearance time (e.g. "15.5 h" or "3.2 days"). Sub-line: "N declarations fully exited". If `avgClearanceHours` is null but `totalExited > 0`, shows totalExited as the headline with label "Declarations fully exited". If `totalExited == 0`, EmptyState with Timer icon.

**b. SCOPE:** Same visible CusDec set; only exited declarations contribute to average.

**c. CALCULATION:**
```csharp
// DashboardCalculator.Clearances (DashboardCalculator.cs:116-129):
var exited = cusDecs.Where(IsExited).ToList();
var durations = new List<double>();
foreach (var c in exited)
{
    var first = FirstMoment(c);  // min(e.At) across all events (nullable)
    var exit  = ExitMoment(c);   // last event's At (by Sequence then At)
    if (first is { } f && exit is { } e && e >= f)
        durations.Add((e - f).TotalHours);
}
double? avg = durations.Count == 0 ? null : Math.Round(durations.Average(), 2);
return new ClearanceSummary(exited.Count, avg);
```
Average = mean of (exit_timestamp − first_event_timestamp) in hours for exited declarations that have both a first and last timestamp where exit >= first. Rounded to 2dp. Null if no qualifying durations. `FirstMoment` = `Events.Where(e=>e.At!=null).Select(e=>e.At).Min()`. `ExitMoment` = last event by Sequence/At tie-break `.At`.

**d. STATUS RULES:** Uses same `IsExited` as StatusCard.

**e. BACKEND TO SCREEN:**
- DTO: `ClearanceSummary(TotalExited, AvgClearanceHours?)` → `clearances`
- Frontend: `TotalClearances` receives `clearances={summary?.clearances}`
- `c.totalExited ?? 0`, `formatHours(c.avgClearanceHours ?? null)`
- `formatHours`: `hours < 48 → "${parseFloat(hours.toFixed(1))} h"`, else `"${parseFloat((hours/24).toFixed(1))} days"` (format.js:33-37)
- 48h boundary: 48h is shown as "2 days" (48/24 = 2). 47.9h → "47.9 h". The `parseFloat` strips trailing zeros.

**f. EDGE CASES:**
- No usable subs → 0 exited → EmptyState
- Exited but all lack timestamps → `avg = null` → shows count only
- Very large: no overflow protection; `formatHours` would show days

**g. PERFORMANCE:** In-memory. No extra DB query.

---

### 3.7 — PriorityStream

**a. SHOWS:** Eyebrow "Alerts", title "Priority stream". Up to 5 notifications, newest first. Each shows: title (or "Notification" fallback), message (optional), formatted timestamp "DD Mon YYYY, HH:MM". Unseen items have a `dash-stream__item--unseen` class (highlighted dot). Footer link "View all notifications →".

**b. SCOPE:** `member_notifications` for the current user's `MemberId` where `is_deleted = false`, ordered by `notification_date_time DESC`, TAKE 5. No subscription filter.

**c. CALCULATION:**
```csharp
// DashboardSupport.LoadRecentNotificationsAsync (DashboardSupport.cs:73-82):
await db.MemberNotifications
    .Where(n => n.MemberId == memberId && !n.IsDeleted)
    .OrderByDescending(n => n.NotificationDateTime)
    .Take(5)
    .Select(n => new DashboardNotification(n.MemberNotificationId, n.Title, n.Message, n.NotificationDateTime, n.IsSeen))
    .ToListAsync(ct);
```

**d. STATUS RULES:** N/A.

**e. BACKEND TO SCREEN:**
- DTO: `IReadOnlyList<DashboardNotification>(Id, Title?, Message?, CreatedAt, IsSeen)` → `recentNotifications`
- Frontend: `PriorityStream` receives `notifications={summary?.recentNotifications}`
- `n.id`, `n.title || 'Notification'`, `n.message` (conditional), `formatDateTime(n.createdAt)`, `n.isSeen` → CSS class
- Unused DTO fields: none
- `portal` prop determines link target only

**f. EDGE CASES:**
- No notifications → EmptyState with Bell icon
- `title` null → "Notification" fallback
- `message` null → message div not rendered

**g. PERFORMANCE:** One SQL query. TAKE 5 at DB level. The `member_notifications` table has index `(member_id, is_deleted, is_seen, notification_date_time)` (snapshot line 2537) — well-suited for this query. No N+1.

---

### 3.8 — SubscriptionQuota (Member only)

**a. SHOWS:** Eyebrow "Subscription", title "Subscription quota". Three mini-tiles: Pending / Active / Expired. Body state depends on `active` and `pending` counts:
- `active > 0`: shows nearest-expiry subscription (company name + "Expires DD Mon YYYY") + "View all subscriptions" link
- `active == 0 && pending > 0`: "N requests awaiting approval" message with link to /member/requests
- `active == 0 && pending == 0`: EmptyState with BadgeCheck icon and "Request a subscription" button

**b. SCOPE:**
- Counts: ALL the member's `member_subscriptions` and `subscription_requests` (not gated by usability/HMAC) for display counters. CONFIRMED: MemberDashboardService.cs:43-50 — `SubscriptionCounts` receives the full `subs` list (not `usableSubs`).
- Nearest expiry: `usableSubs` (after HMAC gate), ordered by `ExpiryDate ASC`, first record. CONFIRMED: MemberDashboardService.cs:67-69.
- Pending = count of requests where status = `Pending(0)` and `is_deleted != true`.
- Active = count where `MemberSubscriptionStatusEnum == Activate(1)` AND `ExpiryDate >= today` (Colombo midnight).
- Expired = count where `MemberSubscriptionStatusEnum == Expired(4)` OR (`ExpiryDate != null` AND `ExpiryDate < today`). CONFIRMED: SubscriptionUsability.cs:70-81.

**c. CALCULATION:**
```csharp
// DashboardCalculator.SubscriptionCounts (DashboardCalculator.cs:136-156):
var pending = requestStatuses.Count(s => s == (int)SubscriptionRequestStatusEnum.Pending);
var active  = subs.Count(s => SubscriptionUsability.IsActiveForDisplay(s.StatusEnum, s.ExpiryDate, today));
var expired = subs.Count(s => SubscriptionUsability.IsExpiredForDisplay(s.StatusEnum, s.ExpiryDate, today));
```
`today` = Colombo midnight as UTC DateTimeOffset. No company active check for display counts. HMAC not applied. Active and expired both use `ExpiryDate >= today` / `< today` as the boundary — they cannot disagree.

**d. STATUS RULES:** N/A for subscription tiles.

**e. BACKEND TO SCREEN:**
- DTO (`MemberDashboardSummary`):
  - `Subscriptions: SubscriptionCounts(Pending, Active, Expired)` → `subscriptions`
  - `NearestExpiry: NearestExpiry?(CompanyName, SubscriptionType, StartDate, ExpiryDate, DaysTotal, DaysUsed, DaysRemaining)` → `nearestExpiry`
- Frontend: `SubscriptionQuota` uses `counts.pending`, `counts.active`, `counts.expired`, `nearest.companyName`, `nearest.expiryDate`
- **Unused DTO fields:** `nearest.subscriptionType`, `nearest.startDate`, `nearest.daysTotal`, `nearest.daysUsed`, `nearest.daysRemaining` are present in the DTO but **never read** by `SubscriptionQuota.jsx`
- `formatDate(nearest.expiryDate)` → "DD Mon YYYY" (en-GB)

**f. EDGE CASES:**
- No subscriptions or requests → 0/0/0 tiles → EmptyState with button
- `nearest` null → no expiry row rendered (guarded by `{nearest && ...}` at SubscriptionQuota.jsx:51)
- A subscription with status=Activate but past expiry → counted in expired, not active (IsActiveForDisplay checks both status AND expiry)

**g. PERFORMANCE:** In-memory counts. No extra DB queries.

---

### 3.9 — SubscriptionStatusWidget (Company only)

**a. SHOWS:** Card "Subscription overview". Three `StatTile` components: Pending requests (amber), Active (green), Expired (danger). Each tile is a clickable link: Pending → `/company/requests?status=0`; Active → `/company/subscriptions?status=1`; Expired → `/company/subscriptions?status=4`.

**b. SCOPE:**
- `subs`: ALL `member_subscriptions WHERE company_id IN $companyIds`. Not gated by member ownership; includes subscriptions by any member under those companies. CONFIRMED: CompanyDashboardService.cs:54-57.
- `requestStatuses`: `subscription_requests WHERE company_id IN $companyIds AND member_id != $masterId AND is_deleted != true`. Excludes the master's own requests.
- Active/Expired/Pending: same `DashboardCalculator.SubscriptionCounts` as Member.

**c. CALCULATION:** Same as 3.8 (c). `today` = Colombo midnight.

**d. STATUS RULES:** N/A.

**e. BACKEND TO SCREEN:**
- Same `SubscriptionCounts(Pending, Active, Expired)` → `subscriptions`
- `subscriptions?.pending ?? 0`, `subscriptions?.active ?? 0`, `subscriptions?.expired ?? 0`
- Unused: none

**f. EDGE CASES:**
- Master administers no companies → `companyIds` empty → `subs=[]`, `requestStatuses=[]` → 0/0/0
- No requests → Pending = 0

**g. PERFORMANCE:** In-memory. No extra DB queries.

---

### 3.10 — PaymentSummaryCard (Company only)

**a. SHOWS:** Eyebrow "Payments", title "Payment summary". Three rows: Total CIF value, Total tax paid, Inspection recoveries — all in LKR format `"LKR 1,234,567"`.

**b. SCOPE:** `cus_dec_payment_summaries` table, matched where `substring(declarant_tin_number,1,9) IN $companyKeys` OR `substring(consignee_tin_number,1,9) IN $companyKeys`. Includes ALL payment summary rows for those companies regardless of subscription status or usability. No time window. `$companyKeys` = first-9-chars of TIN for each company in `company_member_mappings`.

**c. CALCULATION:**
```csharp
// CompanyDashboardService.LoadPaymentSummaryAsync (CompanyDashboardService.cs:97-118):
var totals = await _db.CusDecPaymentSummaries
    .Where(p =>
        (p.DeclarantTinNumber != null && companyKeys.Contains(p.DeclarantTinNumber.Substring(0, 9))) ||
        (p.ConsigneeTinNumber != null && companyKeys.Contains(p.ConsigneeTinNumber.Substring(0, 9))))
    .GroupBy(_ => 1)
    .Select(g => new {
        Cif        = g.Sum(x => x.TotalCif ?? 0m),
        Tax        = g.Sum(x => x.TotalTaxPaid ?? 0m),
        Inspection = g.Sum(x => x.InspectionRecoveries ?? 0m),
    })
    .FirstOrDefaultAsync(ct);
```
Null columns treated as 0 by `?? 0m`. SUM across all matched rows. No rounding (database precision: 28,2). Single grouped query. If `companyKeys` empty → returns `PaymentSummary(0,0,0)` without hitting DB.

**d. STATUS RULES:** N/A.

**e. BACKEND TO SCREEN:**
- DTO: `PaymentSummary(TotalCif, TotalTaxPaid, InspectionRecoveries)` → `paymentSummary`
- Frontend: `PaymentSummaryCard` receives `payment={summary?.paymentSummary}`
- `p.totalCif`, `p.totalTaxPaid`, `p.inspectionRecoveries` → `formatLkr(value)` = `Intl.NumberFormat('en-LK', {style:'currency',currency:'LKR',maximumFractionDigits:0}).format(Number(value)||0)` (format.js:19-25)
- `Number(undefined)` = NaN → `NaN || 0` = 0 → "LKR 0" (graceful null handling)

**f. EDGE CASES:**
- No companies → `PaymentSummary(0,0,0)` → "LKR 0" for all rows
- NULL amounts in DB → treated as 0

**g. PERFORMANCE:** One DB query. GroupBy + Sum pushed to DB. No N+1.

---

### 3.11 — Bell Dot (Unread notification count)

**a. SHOWS:** A dot on the bell icon in the header rail/mobile bar when `unread > 0`. Aria-label: "Notifications, N unread" or "Notifications".

**b. SCOPE:** `member_notifications WHERE member_id=$me AND !is_deleted AND !is_seen`. Table `member_notifications` has compound index `(member_id, is_deleted, is_seen, notification_date_time)` (snapshot line 2537) — well-suited for a COUNT query.

**c. CALCULATION:** `db.MemberNotifications.CountAsync(n => n.MemberId == memberId && !n.IsDeleted && !n.IsSeen)` (DashboardSupport.cs:84-87). Single integer.

**d–e.** No transformation. `d?.unread ?? 0` on the frontend (PortalLayout.jsx:97).

**f. REFETCH:** Re-fetched on every route navigation (`useEffect([refreshUnread, location.pathname])` PortalLayout.jsx:99). `refreshUnread` is also exposed via `PortalChromeContext` so the notifications page can call it after marking all as read.

**g. PERFORMANCE:** COUNT query with good index. No N+1.

---

## PART 4 — Consistency

### Status decision table

| Location | Mechanism | Tables | IsHidden applied? | Shared code |
|---|---|---|---|---|
| **Dashboard StatusCard** | `DashboardCalculator.CurrentStatus` — highest Sequence, tie-break by At (ascending, take last) | `cus_dec_statuses` only | **NO** | `DashboardCalculator.cs` |
| **Dashboard MonthlyCompleted** | `DashboardCalculator.IsExited` → `CurrentStatus` | `cus_dec_statuses` only | **NO** | `DashboardCalculator.cs` |
| **Dashboard Clearances** | `DashboardCalculator.IsExited` → `CurrentStatus` | `cus_dec_statuses` only | **NO** | `DashboardCalculator.cs` |
| **CusDec list page (tracking tab)** | `CusDecService.ResolveCurrentStatus` — OrderByDescending(At), filter `!IsHidden`, take first | `cus_dec_statuses` + `cus_dec_inspect_statuses` (merged) | **YES** | `CusDecService.cs:762` |
| **CusDec detail popup** | Same `ResolveCurrentStatus` | Same | **YES** | `CusDecService.cs:382` |
| **CusDec timeline popup** | `ResolveCurrentStatus` on merged rows | Same | **YES** | `CusDecService.cs:540` |
| **CusDec list IsExited hint** | `LoadExitedIdsAsync` — EXISTS raw ASYCUDA status IN ["Totally exited","Cancelled"] | `cus_dec_statuses` + `cus_dec_inspect_statuses` | Not applicable (raw status comparison) | `CusDecService.cs:735` |

**Two additional divergences:**

1. **Dashboard uses `cus_dec_statuses` only.** `LoadVisibleCusDecsAsync` fetches `db.CusDecStatuses` only (DashboardSupport.cs:55). `CusDecService.ResolveCurrentStatus` merges `cus_dec_statuses` AND `cus_dec_inspect_statuses`. A CusDec whose most recent status is in `cus_dec_inspect_statuses` will show a different current status on the dashboard vs. the list/detail page.

2. **Sort direction differs.** Dashboard `CurrentStatus` orders ascending and takes `.LastOrDefault()` — this uses `Sequence` primarily. CusDec list `ResolveCurrentStatus` orders by `At DESC` and takes first after filtering hidden. If Sequence and At disagree (or Sequence is null), the two can pick different events.

### Cross-screen number comparison

| Dashboard element | Comparable screen | Same scope? | Same rules? | Known difference |
|---|---|---|---|---|
| StatusCard Processing count | CusDec list tab "In Progress" | **NO** — dashboard: all visible CusDecs (usable subs, TIN match, HMAC); list: single subscription, side-scoped, SQL tab filter on claimed/disclaimed/completed columns | Different | Tab filter in list uses claimed/completed columns; dashboard uses status string |
| StatusCard Exited count | CusDec list tab "Completed" (completedAt != null) | **NO** — same scope difference + "Completed" tab = `completedAt != null`; dashboard Exited = current ASYCUDA status | Different | A declaration can be "Exited" on dashboard (current status = "Totally exited") but not in "Completed" tab (user hasn't pressed Complete); and vice versa |
| StatusCard Cancelled count | No direct comparable tab | — | — | — |
| MonthlyCompleted (exits this year) | No comparable screen | — | — | — |
| WeeklyComparison (registrations) | No comparable screen | — | — | — |
| TotalClearances (exited + avg) | No comparable screen | — | — | — |
| SubscriptionQuota Active count | Subscriptions page `/member/subscriptions` | INFERRED same (both use display-only IsActiveForDisplay) | Likely same | — |
| SubscriptionStatusWidget Active | Master subscriptions page `/company/subscriptions?status=1` | Likely same display rules | Likely same | — |
| PaymentSummaryCard | No comparable screen in current HEAD | — | — | — |

---

## PART 5 — Tests

### Unit tests (DashboardCalculatorTests.cs — Cdns.Application.Tests)

| Element / Rule | Test(s) | What they assert |
|---|---|---|
| `CurrentStatus` — highest sequence wins | `CurrentStatus_uses_highest_sequence_not_insertion_order` | Correct status selected regardless of insertion order |
| `CountCusDecs` — buckets sum to total | `CountCusDecs_buckets_sum_to_total_and_processing_is_remainder` | 4 decls → correct Processing/Exited/Cancelled split |
| Case-insensitive match | `CurrentStatus_matching_is_case_insensitive` | "totally EXITED" matches |
| `MonthlyCompleted` — 12 months, year filter | `MonthlyCompleted_counts_exits_by_month_and_returns_all_twelve` | Correct monthly counts; prior year ignored |
| `Weekly` — 4 windows, oldest first | `Weekly_returns_four_rolling_windows_oldest_first` | Correct window starts and counts |
| `WeeklyAverage` — mean of 4 | `WeeklyAverage_is_mean_of_window_counts` | Arithmetic correct |
| `Clearances` — average first-to-exit | `Clearances_averages_first_to_exit_hours_only_for_exited` | 2 exited → avg 15h |
| `Clearances` — null avg when none exited | `Clearances_avg_is_null_when_no_exited_declarations` | Returns null avg |
| `SubscriptionCounts` | `SubscriptionCounts_applies_pending_active_expired_rules` | Correct Pending/Active/Expired |

**Database provider for Application.Tests:** not applicable — `DashboardCalculatorTests` is pure in-memory, no DB.

### Integration tests

No integration tests for `MemberDashboardService` or `CompanyDashboardService`. **CONFIRMED**: searching all infrastructure test files finds no reference to `MemberDashboardService`, `CompanyDashboardService`, or `DashboardSummary`.

**Infrastructure.Tests** database provider: `UseInMemoryDatabase` for most tests (TestHelpers.cs:20). An Npgsql context is available but only used for schema checks (TestHelpers.cs:46).

### Elements with no test coverage

- Full `MemberDashboardService.GetSummaryAsync` (integration)
- Full `CompanyDashboardService.GetSummaryAsync` (integration)
- `DashboardSupport.LoadVisibleCusDecsAsync` (TIN-matching, N+1 behavior)
- `DashboardSupport.LoadRecentNotificationsAsync`
- `PaymentSummaryCard` payment calculation
- Nearest expiry selection and `ToNearestExpiry` computation
- `AsycudaStatusResolver` interaction with dashboard (IsHidden NOT applied — no test asserts this)
- Company dashboard scoping (master exclusion from pending count)
- Subscription display counts vs. usable-subscription gate difference
- All frontend components

---

## PART 6 — Check Queries

> These queries reproduce what the current code calculates. Do not run them against `cdns_dev`.
> Replace the clearly-marked values at the top of each query before use.
> `member_id = 4` is used as the example member.

---

### Q1 — Member: Subscription counts (Pending/Active/Expired)

```sql
-- Parameters
-- :member_id BIGINT = 4
-- :today_utc TIMESTAMPTZ = '2026-12-02 18:30:00+00'  (Colombo midnight 2026-12-03 00:00 → UTC 18:30 previous day)

SELECT
  COUNT(*) FILTER (WHERE sr.subscription_request_status_enum = 0) AS pending_requests,
  COUNT(*) FILTER (
    WHERE ms.member_subscription_status_enum = 1
      AND ms.expiry_date IS NOT NULL
      AND ms.expiry_date >= :today_utc
  ) AS active_subs,
  COUNT(*) FILTER (
    WHERE ms.member_subscription_status_enum = 4
       OR (ms.expiry_date IS NOT NULL AND ms.expiry_date < :today_utc)
  ) AS expired_subs
FROM (
  SELECT member_subscription_status_enum, expiry_date
  FROM member_subscriptions
  WHERE member_id = :member_id
) ms
CROSS JOIN LATERAL (
  SELECT subscription_request_status_enum
  FROM subscription_requests
  WHERE member_id = :member_id
    AND is_deleted IS NOT TRUE
) sr
-- NOTE: This cross join is not accurate for a row-count approach; better:
```

Rewritten correctly:

```sql
-- :member_id BIGINT = 4
-- :today_utc TIMESTAMPTZ = '2026-12-02 18:30:00+00'

WITH subs AS (
  SELECT member_subscription_status_enum, expiry_date
  FROM member_subscriptions
  WHERE member_id = :member_id
),
reqs AS (
  SELECT subscription_request_status_enum
  FROM subscription_requests
  WHERE member_id = :member_id
    AND is_deleted IS NOT TRUE
)
SELECT
  (SELECT COUNT(*) FROM reqs WHERE subscription_request_status_enum = 0) AS pending,
  (SELECT COUNT(*) FROM subs
   WHERE member_subscription_status_enum = 1
     AND expiry_date IS NOT NULL
     AND expiry_date >= :today_utc)                                       AS active,
  (SELECT COUNT(*) FROM subs
   WHERE member_subscription_status_enum = 4
      OR (expiry_date IS NOT NULL AND expiry_date < :today_utc))          AS expired;
```

---

### Q2 — Member: CusDec status counts (Processing/Exited/Cancelled)

**Prerequisite — usable subscription TIN keys:** This requires knowing which subscriptions pass the usability gate AND the HMAC check. The HMAC check **cannot be done in SQL** — you must supply the list of TIN keys from usable subscriptions by hand after running the HMAC verification in code.

```sql
-- :member_id BIGINT = 4
-- :decl_keys TEXT[] = ARRAY['123456789']   -- first-9-char TINs from declarant subscriptions (after HMAC verify)
-- :cons_keys TEXT[] = ARRAY['987654321']   -- first-9-char TINs from consignee subscriptions (after HMAC verify)
-- NOTE: status resolution uses only cus_dec_statuses (NOT cus_dec_inspect_statuses)
-- NOTE: IsHidden is NOT applied for dashboard counts

WITH visible_cusdecs AS (
  SELECT c.cus_dec_id, c.office_code
  FROM cus_decs c
  WHERE
    (c.declarant_tin_number IS NOT NULL AND substring(c.declarant_tin_number, 1, 9) = ANY(:decl_keys))
    OR
    (c.consignee_tin_number IS NOT NULL AND substring(c.consignee_tin_number, 1, 9) = ANY(:cons_keys))
),
current_status AS (
  SELECT
    vc.cus_dec_id,
    -- Pick last event: highest cus_dec_status_number, tie-break by status_date_time
    (
      SELECT
        COALESCE(
          (SELECT cdns_status FROM cus_dec_status_mappings
           WHERE asycuda_status = s.status AND office_code = vc.office_code LIMIT 1),
          (SELECT cdns_status FROM cus_dec_status_mappings
           WHERE asycuda_status = s.status AND (office_code IS NULL OR office_code = '') LIMIT 1),
          s.status
        )
      FROM cus_dec_statuses s
      WHERE s.cus_dec_id = vc.cus_dec_id
      ORDER BY
        COALESCE(s.cus_dec_status_number, -2147483648) DESC,
        COALESCE(s.status_date_time, '1970-01-01'::timestamptz) DESC
      LIMIT 1
    ) AS cdns_status
  FROM visible_cusdecs vc
)
SELECT
  COUNT(*)                                                              AS total,
  COUNT(*) FILTER (WHERE lower(cdns_status) = 'totally exited')        AS exited,
  COUNT(*) FILTER (WHERE lower(cdns_status) = 'cancelled')             AS cancelled,
  COUNT(*) FILTER (WHERE lower(cdns_status) NOT IN ('totally exited','cancelled')
                      OR cdns_status IS NULL)                          AS processing
FROM current_status;
```

**Note:** The COALESCE for status resolution is INFERRED — `AsycudaStatusResolver` loads the mapping table and applies office-specific then default lookups. The exact SQL depends on data in `cus_dec_status_mappings`. The `cus_dec_status_number` sort (instead of DISTINCT ON) reflects the C# `OrderBy(e => e.Sequence ?? int.MinValue).ThenBy(e => e.At ?? DateTime.MinValue).LastOrDefault()` — which in SQL terms is ORDER BY sequence ASC NULLS FIRST, at ASC NULLS FIRST, LIMIT 1 from the last row. The above query uses DESC to get the last row with LIMIT 1.

---

### Q3 — Member: Monthly completed (exits per month, current year)

```sql
-- :decl_keys TEXT[] = ARRAY['123456789']
-- :cons_keys TEXT[] = ARRAY['987654321']
-- :year INT = 2026

WITH visible AS (
  SELECT c.cus_dec_id, c.office_code
  FROM cus_decs c
  WHERE
    (c.declarant_tin_number IS NOT NULL AND substring(c.declarant_tin_number,1,9) = ANY(:decl_keys))
    OR
    (c.consignee_tin_number IS NOT NULL AND substring(c.consignee_tin_number,1,9) = ANY(:cons_keys))
),
exit_times AS (
  SELECT
    vc.cus_dec_id,
    (
      SELECT s.status_date_time
      FROM cus_dec_statuses s
      WHERE s.cus_dec_id = vc.cus_dec_id
      ORDER BY
        COALESCE(s.cus_dec_status_number, -2147483648) DESC,
        COALESCE(s.status_date_time, '1970-01-01'::timestamptz) DESC
      LIMIT 1
    ) AS exit_at,
    (
      SELECT COALESCE(
        (SELECT cdns_status FROM cus_dec_status_mappings WHERE asycuda_status = s.status AND office_code = vc.office_code LIMIT 1),
        (SELECT cdns_status FROM cus_dec_status_mappings WHERE asycuda_status = s.status AND (office_code IS NULL OR office_code='') LIMIT 1),
        s.status
      )
      FROM cus_dec_statuses s
      WHERE s.cus_dec_id = vc.cus_dec_id
      ORDER BY
        COALESCE(s.cus_dec_status_number, -2147483648) DESC,
        COALESCE(s.status_date_time, '1970-01-01'::timestamptz) DESC
      LIMIT 1
    ) AS cdns_status
  FROM visible vc
)
SELECT
  m.month,
  COUNT(et.cus_dec_id) AS count
FROM generate_series(1,12) m(month)
LEFT JOIN exit_times et
  ON lower(et.cdns_status) = 'totally exited'
  AND et.exit_at IS NOT NULL
  AND EXTRACT(YEAR FROM (et.exit_at AT TIME ZONE 'Asia/Colombo')) = :year
  AND EXTRACT(MONTH FROM (et.exit_at AT TIME ZONE 'Asia/Colombo')) = m.month
GROUP BY m.month
ORDER BY m.month;
```

---

### Q4 — Member: Weekly registered (last 4 × 7-day windows)

```sql
-- :decl_keys TEXT[] = ARRAY['123456789']
-- :cons_keys TEXT[] = ARRAY['987654321']
-- :today_colombo DATE = '2026-12-02'   (current date in Asia/Colombo)

WITH visible AS (
  SELECT c.registration_date
  FROM cus_decs c
  WHERE c.registration_date IS NOT NULL
    AND (
      (c.declarant_tin_number IS NOT NULL AND substring(c.declarant_tin_number,1,9) = ANY(:decl_keys))
      OR
      (c.consignee_tin_number IS NOT NULL AND substring(c.consignee_tin_number,1,9) = ANY(:cons_keys))
    )
),
windows(k, week_start, week_end) AS (
  VALUES
    (3, :today_colombo - 27, :today_colombo - 21),  -- oldest
    (2, :today_colombo - 20, :today_colombo - 14),
    (1, :today_colombo - 13, :today_colombo - 7),
    (0, :today_colombo - 6,  :today_colombo)         -- newest
)
SELECT
  w.week_start,
  COUNT(v.registration_date) AS registered
FROM windows w
LEFT JOIN visible v
  ON (v.registration_date AT TIME ZONE 'Asia/Colombo')::date BETWEEN w.week_start AND w.week_end
GROUP BY w.week_start, w.k
ORDER BY w.k;
```

---

### Q5 — Member: Clearances (total exited + avg hours)

```sql
-- :decl_keys TEXT[] = ARRAY['123456789']
-- :cons_keys TEXT[] = ARRAY['987654321']

WITH visible AS (
  SELECT c.cus_dec_id, c.office_code
  FROM cus_decs c
  WHERE
    (c.declarant_tin_number IS NOT NULL AND substring(c.declarant_tin_number,1,9) = ANY(:decl_keys))
    OR
    (c.consignee_tin_number IS NOT NULL AND substring(c.consignee_tin_number,1,9) = ANY(:cons_keys))
),
exited_durations AS (
  SELECT
    vc.cus_dec_id,
    (SELECT MIN(s.status_date_time) FROM cus_dec_statuses s WHERE s.cus_dec_id = vc.cus_dec_id AND s.status_date_time IS NOT NULL) AS first_at,
    (
      SELECT s.status_date_time
      FROM cus_dec_statuses s
      WHERE s.cus_dec_id = vc.cus_dec_id
      ORDER BY COALESCE(s.cus_dec_status_number,-2147483648) DESC,
               COALESCE(s.status_date_time,'1970-01-01'::timestamptz) DESC
      LIMIT 1
    ) AS exit_at,
    lower((
      SELECT COALESCE(
        (SELECT cdns_status FROM cus_dec_status_mappings WHERE asycuda_status = s.status AND office_code=vc.office_code LIMIT 1),
        (SELECT cdns_status FROM cus_dec_status_mappings WHERE asycuda_status = s.status AND (office_code IS NULL OR office_code='') LIMIT 1),
        s.status
      )
      FROM cus_dec_statuses s
      WHERE s.cus_dec_id = vc.cus_dec_id
      ORDER BY COALESCE(s.cus_dec_status_number,-2147483648) DESC,
               COALESCE(s.status_date_time,'1970-01-01'::timestamptz) DESC
      LIMIT 1
    )) AS cdns_status
  FROM visible vc
)
SELECT
  COUNT(*) FILTER (WHERE cdns_status = 'totally exited') AS total_exited,
  ROUND(
    AVG(
      EXTRACT(EPOCH FROM (exit_at - first_at)) / 3600.0
    ) FILTER (WHERE cdns_status = 'totally exited' AND first_at IS NOT NULL AND exit_at IS NOT NULL AND exit_at >= first_at),
    2
  ) AS avg_clearance_hours
FROM exited_durations;
```

---

### Q6 — Member: Recent notifications (top 5)

```sql
-- :member_id BIGINT = 4

SELECT member_notification_id, title, message, notification_date_time, is_seen
FROM member_notifications
WHERE member_id = :member_id
  AND is_deleted = false
ORDER BY notification_date_time DESC
LIMIT 5;
```

---

### Q7 — Company: Payment summary

```sql
-- :company_keys TEXT[] = ARRAY['123456789','987654321']
-- (first-9-char TINs of all companies under the master, from company_member_mappings)

SELECT
  COALESCE(SUM(total_cif), 0)              AS total_cif,
  COALESCE(SUM(total_tax_paid), 0)         AS total_tax_paid,
  COALESCE(SUM(inspection_recoveries), 0)  AS inspection_recoveries
FROM cus_dec_payment_summaries
WHERE
  (declarant_tin_number IS NOT NULL AND substring(declarant_tin_number,1,9) = ANY(:company_keys))
  OR
  (consignee_tin_number IS NOT NULL AND substring(consignee_tin_number,1,9) = ANY(:company_keys));
```

---

### Q8 — Unread notification count

```sql
-- :member_id BIGINT = 4

SELECT COUNT(*) AS unread
FROM member_notifications
WHERE member_id = :member_id
  AND is_deleted = false
  AND is_seen = false;
```

---

## PART 7 — Summary

### Element table

| Dashboard | Element | Source tables | Scope | Date column | Status rule | Calculated in | Tests |
|---|---|---|---|---|---|---|---|
| Both | PerformanceAnnually | `cus_dec_statuses`, `cus_dec_status_mappings` | Usable subs (B01+B02) × TIN[0:9] | `status_date_time` (exit moment) | Seq↑ At↑ LastOrDefault; "Totally exited" | Backend memory | Unit (DashboardCalculatorTests) |
| Both | WeeklyComparison | `cus_decs`, `cus_dec_statuses`, `cus_dec_status_mappings` | Same | `registration_date` (CusDec) | N/A | Backend memory | Unit |
| Both | StatusCard | `cus_dec_statuses`, `cus_dec_status_mappings` | Same | N/A | Same as above | Backend memory | Unit |
| Both | TotalClearances | `cus_dec_statuses`, `cus_dec_status_mappings` | Same | `status_date_time` (first + exit) | Same | Backend memory | Unit |
| Both | PriorityStream | `member_notifications` | member_id only, !is_deleted, top 5 | `notification_date_time` | N/A | Database (SQL ORDER BY + TAKE 5) | None |
| Member | SubscriptionQuota | `member_subscriptions`, `subscription_requests` | All member's rows (display: no company/HMAC gate); nearest expiry: usable only | `expiry_date` | Active = status=1 + expiry>=today; Expired = status=4 OR expiry<today | Backend memory | Unit (SubscriptionCounts) |
| Company | SubscriptionStatusWidget | `member_subscriptions`, `subscription_requests` | All subs under master's companies; pending excludes master's own requests | `expiry_date` | Same | Backend memory | Unit |
| Company | PaymentSummaryCard | `cus_dec_payment_summaries` | TIN[0:9] match for master's companies | None (all-time aggregate) | N/A | Database (SUM in SQL) | None |
| Both | Bell dot | `member_notifications` | member_id, !is_deleted, !is_seen | N/A | N/A | Database (COUNT) | None |

---

### Observations

**OBS-1 — Dashboard status resolution ignores `IsHidden`**
File: `DashboardCalculator.cs:26-33` (CurrentStatus) vs. `CusDecService.cs:762-770` (ResolveCurrentStatus).  
The dashboard `CurrentStatus` picks the last event ordered by Sequence/At and returns its `CdnsStatus` without checking `IsHidden`. The CusDec list `ResolveCurrentStatus` filters `!IsHidden` before picking the most recent visible row. If the highest-sequence status row maps to `IsHidden=true`, the dashboard will count the declaration under that (hidden) status while the list page will show the most recent visible status. Concrete case: a CusDec whose highest-sequence row has an ASYCUDA status mapped to `IsShow=false` → dashboard shows it as Processing (or the hidden label), list page shows an older visible status.

**OBS-2 — Dashboard uses `cus_dec_statuses` only; list/detail/timeline merge both tables**
File: `DashboardSupport.cs:55` vs. `CusDecService.cs:504-514`.  
Dashboard does not load `cus_dec_inspect_statuses`. If a declaration's most recent status is in the inspection table, the dashboard will show an older status from `cus_dec_statuses` (or no status if that table has no rows). The StatusCard, MonthlyCompleted, and Clearances counts could all be incorrect for such declarations.

**OBS-3 — Potential duplicate CusDec counting**
File: `DashboardSupport.cs:46-62`.  
`LoadVisibleCusDecsAsync` queries `cus_decs` with `OR` on declarant vs. consignee TIN. A member with both a Declarant and a Consignee subscription to the same company (same TIN) would have that company's TIN in both `declKeys` and `consKeys`. The resulting SQL `WHERE (decl_tin LIKE $key) OR (cons_tin LIKE $key)` would still return each CusDec once (it's an OR on the same row). However, if two *different* company subscriptions yield TIN keys where the same CusDec's declarant TIN matches one key and its consignee TIN matches another, it still returns once. No DISTINCT is applied, but the `OR` on a single row prevents duplication at the row level. INFERRED safe from SQL semantics, but should be verified with real data.

**OBS-4 — Unused DTO fields in `NearestExpiry`**
File: `DashboardModels.cs:17-23` vs. `SubscriptionQuota.jsx:54-55`.  
`NearestExpiry` has 7 fields; `SubscriptionQuota` only reads `companyName` and `expiryDate`. Fields `subscriptionType`, `startDate`, `daysTotal`, `daysUsed`, `daysRemaining` are computed on the backend (`ToNearestExpiry` MemberDashboardService.cs:88-98) and serialised but never consumed by the UI.

**OBS-5 — `CusDecCounts.Total` unused**
File: `DashboardModels.cs:8` vs. `StatusCard.jsx:9-13`.  
`StatusCard` reads `c.processing`, `c.exited`, `c.cancelled` but not `c.total`. The total can be derived as sum of the three displayed counts; the separate field is wasted bandwidth.

**OBS-6 — Status label mismatch: "Exited" on dashboard vs. "Completed" pill**
File: `StatusCard.jsx:11` label is "Exited"; pill reads "Completed" (tone: green). This may be intentional branding (CusDec jargon "exited" = "cleared"), but the label above the number says "Exited" while the pill says "Completed" — a user comparing to the CusDec list "Completed" tab (which is column-based: `completedAt != null`) would see different numbers (see Part 4 Consistency).

**OBS-7 — `cus_dec_status_mappings` loaded per request, not cached**
File: `DashboardSupport.cs:62` / `CusDecService.cs:211`.  
`AsycudaStatusResolver.LoadAsync` is called on every dashboard request and CusDec list request. It loads the full `cus_dec_status_mappings` table each time. No server-side cache. For high-traffic scenarios this is a repeated full-table scan.

**OBS-8 — Potential N+1 in `LoadVisibleCusDecsAsync`**
File: `DashboardSupport.cs:55-60`.  
The `Statuses` subquery is projected inside a `.Select()` LINQ expression using `.ToList()`. EF Core may evaluate this as a correlated subquery (translated to SQL) or may fall back to client evaluation with one SELECT per CusDec. The correct behavior depends on the EF Core query translation. INFERRED potential N+1 — needs profiling.

**OBS-9 — `admin` branch commit deletes entire dashboard stack**
Commit `d87d7e7` on branch `admin` (ahead of HEAD) removes `DashboardCalculator.cs`, both service files, all models, and replaces them with a different structure. When this branch is merged, all findings in this report will need re-auditing.

---

### What could not be determined

| Item | Why unclear | What would settle it |
|---|---|---|
| Whether `LoadVisibleCusDecsAsync` generates N+1 SQL or a single correlated query | EF Core translation of nested `.ToList()` inside LINQ `.Select()` is ambiguous without EF logging | Run with `EnableSensitiveDataLogging` and log the generated SQL |
| Actual values in `cus_dec_status_mappings` (which ASYCUDA codes map to "Totally exited", which are `IsHidden=true`) | Table not readable per audit rules | SELECT from the table on a test DB |
| Whether duplicate CusDec loading is possible in practice | Depends on whether a member can hold both Declarant and Consignee subscriptions to the same company where the same CusDec row matches both OR branches with different TIN keys | Check if business rules allow it; query `member_subscriptions` for such cases |
| NearestExpiry behavior when multiple usable subscriptions expire on the same day | `usableSubs.OrderBy(s => s.ExpiryDate).FirstOrDefault()` picks first by expiry; tie-break within same expiry is insertion order (EF materialization) | Test with two same-expiry subscriptions |
