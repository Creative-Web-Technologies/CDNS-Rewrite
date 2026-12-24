# 00 — Project Inventory

**Audit part 1 of 6 — inventory only. No fixes.**

---

## Section 1 — Branch & Commit

| Field | Value |
|-------|-------|
| Branch | `feature/QA-Testing` |
| Commit hash | `4792955f96869d055a762e0fca204c08071e4d40` |
| Commit date | 2026-12-01 10:52:39 +0530 |
| git status | `?? docs/audit/` (only untracked file is this audit output) |

---

## Section 2 — Solution & Folder Structure

### .NET Projects

No `.sln` file exists; projects are referenced directly.

| Project | Type | Purpose | References |
|---------|------|---------|------------|
| `Cdns.Domain` | SDK (class library) | Entities, enums — no deps | (none) |
| `Cdns.Application` | SDK (class library) | Interfaces, DTOs, domain logic, feature contracts | `Cdns.Domain` |
| `Cdns.Infrastructure` | SDK (class library) | EF Core, services, seed, migrations, external (Oracle/ASYCUDA) | `Cdns.Application`, `Cdns.Domain` (via Application) |
| `Cdns.Api` | `Microsoft.NET.Sdk.Web` | ASP.NET Core web host, controllers, minimal-API endpoints | `Cdns.Application`, `Cdns.Infrastructure` |
| `Cdns.Worker` | `Microsoft.NET.Sdk.Worker` | Background worker (ASYCUDA cusdec sync, 10-min interval) | `Cdns.Application`, `Cdns.Infrastructure` |
| `Cdns.Application.Tests` | SDK test | xUnit tests for Application layer + Infrastructure HMAC service | `Cdns.Application`, `Cdns.Infrastructure` |
| `Cdns.Domain.Tests` | SDK test | xUnit placeholder tests for Domain | `Cdns.Domain` |
| `Cdns.Infrastructure.Tests` | SDK test (IsTestProject=true) | xUnit integration tests (EF InMemory) for Infrastructure services | `Cdns.Api`, `Cdns.Infrastructure`, `Cdns.Worker` |

**Target framework:** net10.0 for all projects.

**Key NuGet packages (Cdns.Infrastructure):**
- `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.3 — PostgreSQL via EF Core
- `EFCore.NamingConventions` 10.0.1 — snake_case column names
- `Oracle.ManagedDataAccess.Core` 23.26.400 — ASYCUDA Oracle read-only connection
- `System.Security.Cryptography.Pkcs` 11.0.0 — HMAC subscription key signing

**Cdns.Api extra packages:**
- `Microsoft.AspNetCore.OpenApi` 10.0.7 — OpenAPI/Swagger (Dev-only: `app.MapOpenApi()`)

**Root `package.json` (at repo root, separate from frontend):**
- `tailwindcss` ^4.3.3, `autoprefixer` ^10.6.2, `@tailwindcss/cli` ^4.3.3 — a Tailwind CLI setup at repo root (not consumed by the main Vite frontend build; likely unused or legacy)

### Frontend Stack

Location: `frontend/`

| Dependency | Version | Role |
|-----------|---------|------|
| `react` | ^19.2.8 | UI framework |
| `react-dom` | ^19.2.8 | DOM renderer |
| `react-router-dom` | ^7.18.5 | Client-side routing |
| `lucide-react` | ^1.73.0 | Icon library |
| `motion` | ^14.14.0 | Animation (Framer Motion successor) |
| `recharts` | ^3.10.1 | Charts |
| `vite` | ^8.3.0 | Build tool |
| `@vitejs/plugin-react` | ^6.1.1 | React plugin for Vite |
| `vite-plugin-svgr` | ^5.2.0 | SVG → React components |
| `oxlint` | ^1.81.0 | Linter |

**Files are `.jsx` / `.js` (not TypeScript).** No TypeScript in the frontend.

**Vite dev proxy:** `/api` → `http://localhost:5030` (`frontend/vite.config.js:21-25`)

---

## Section 3 — File Inventory by Type

### Backend Controllers (`backend/src/Cdns.Api/Controllers/`)

| File | Lines |
|------|-------|
| `CompanyController.cs` | 27 |
| `ContainerController.cs` | 80 |
| `CusDecController.cs` | 144 |
| `MasterController.cs` | 174 |
| `MemberController.cs` | 105 |
| `MemberNotificationsController.cs` | 33 |
| `MemberProfileController.cs` | 106 |
| `MemberSupportController.cs` | 35 |
| `SignupController.cs` | 78 |
| **Total: 9 files** | **782 lines** |

### Minimal API Endpoint Files (`backend/src/Cdns.Api/Endpoints/`)

| File | Lines |
|------|-------|
| `Auth/AuthEndpoints.cs` | 163 |
| `Auth/AuthRequestModels.cs` | 17 |
| `Dev/DevSubscriptionEndpoints.cs` | 42 |
| `Subscriptions/SubscriptionAccessProblem.cs` | 52 |
| **Total: 4 files** | **274 lines** |

### Services (`backend/src/Cdns.Infrastructure/Services/`)

27 files, 4,352 lines total. Key files:

| File | Lines |
|------|-------|
| `Cusdec/CusDecService.cs` | 951 |
| `Subscriptions/MasterSubscriptionRequestService.cs` | 453 |
| `Cusdec/ContainerService.cs` | 325 |
| `SignupService.cs` | 268 |
| `Profile/ProfileService.cs` | 240 |
| `Subscriptions/MasterSubscriptionService.cs` | 232 |
| `Subscriptions/MemberSubscriptionRequestService.cs` | 223 |
| `Auth/MasterActivationService.cs` | 161 |
| `Subscriptions/MemberSubscriptionKeyService.cs` | 159 |
| `Auth/LoginService.cs` | 126 |
| `Dashboard/CompanyDashboardService.cs` | 119 |
| `Cusdec/CusDecSubscriptionScope.cs` | 113 |
| `Subscriptions/SubscriptionAccessService.cs` | 109 |
| `Auth/PasswordResetService.cs` | 102 |
| `Dashboard/MemberDashboardService.cs` | 99 |
| `AsycudaStatusResolver.cs` | 92 |
| `Dashboard/DashboardSupport.cs` | 88 |
| `Auth/MemberLoginSessionIssuer.cs` | 81 |
| `Cusdec/ContainerStatusResolver.cs` | 81 |
| `Notifications/NotificationService.cs` | 79 |
| `Profile/FileSystemProfileImageStorage.cs` | 74 |
| `Subscriptions/MemberSubscriptionService.cs` | 48 |
| `Profile/ImageSniffer.cs` | 39 |
| `Services/Support/SupportContentCache.cs` | 38 |
| `Services/ColomboBusinessClock.cs` | 26 |
| `Services/Support/SupportService.cs` | 19 |
| `Services/Auth/AuthCacheKeys.cs` | 7 |

External services (`backend/src/Cdns.Infrastructure/ExternalServices/`): 2 files
- `AsycudaSyncService.cs` (200 lines) — Oracle ASYCUDA reader
- `FakeEregService.cs` / `ClosedEregService.cs` — not checked (see coverage table)

### Background / Worker Code

| File | Lines |
|------|-------|
| `backend/src/Cdns.Worker/Worker.cs` | 97 |
| `backend/src/Cdns.Worker/Program.cs` | 9 |
| `backend/src/Cdns.Infrastructure/Sync/CusDecSyncProcessor.cs` | 116 |

### Filters / Middleware / Auth Handlers

| File | Lines |
|------|-------|
| `Cdns.Api/Filters/NullCharacterQueryStringFilter.cs` | 50 |
| `Cdns.Api/Authentication/SessionCookieAuthHandler.cs` | 64 |
| `Cdns.Api/Authentication/CurrentUser.cs` | 59 |
| `Cdns.Infrastructure/Persistence/UtcDateTimeOffsetInterceptor.cs` | 44 |
| `Cdns.Infrastructure/Persistence/UtcDateTimeOffsetCommandInterceptor.cs` | 77 |

### Entities (`backend/src/Cdns.Domain/Entities/`)

48 entity files, 987 lines total. Groups:
- `AdminPortalTable/` — 10 entities (User, Group, Module, Menu, MenuItem, MenuItemFunction, AccessControl, LoginUserActivity, Employee, Department)
- `CompanySubscriptionManagement/` — 7 entities (Company, CompanyStatusDetail, CompanyMemberMapping, Subscription, SubscriptionRequest, MemberSubscription, MemberSubscriptionStatusHistory)
- `CusdecTables/` — 15 entities (CusDec, CusDecContainer, CusDecContainerStatus, CusDecItem, CusDecStatus, CusDecInspectStatus, CusDecInspection, CusDecTax, CusDecReadyToProcessSetting, ReadyToProcessConsignee, CusDecInspectionMapping, CusDecInspectionSectionTab, CusDecInspectionSectionTabStatusMapping, CusDecPaymentSummary, ContainerStatusMapping)
- `CustomerSupport/` — 1 entity (CustomerSupportTicket)
- `MemberLoginTables/` — 4 entities (MemberUser, MemberLoginSession, MemberUserLoginDetail, MemberActivityLog)
- `MemberSignupTables/` — 3 entities (Member, TemporaryMember, MemberNotification)
- `SystemInfrastructureAuditing/` — 6 entities (SystemSerial, SystemActivityLog, SystemErrorLog, SmtpMailSetting, TaskScheduleAppDetail, OfficeCode)

### EF Configurations (`backend/src/Cdns.Infrastructure/Persistence/Configurations/`)

48 configuration files, 1,722 lines total. Mirror the entity groups above.

### Migrations (`backend/src/Cdns.Infrastructure/Migrations/`) — NAMES ONLY

| Migration | Date |
|-----------|------|
| `20261122133116_InitialSchema` | 2026-11-22 |
| `20261122151153_AddCheckTinSignupStatusFunction` | 2026-11-22 |
| `20261124163823_AddCusDecCompletion` | 2026-11-24 |
| `20261125054339_AddContainerStatusMappings` | 2026-11-25 |

Plus `CdnsDbContextModelSnapshot.cs` and 4 `*.Designer.cs` files (not opened).

### SQL Files (`backend/src/Cdns.Infrastructure/Persistence/Sql/`)

| File | Purpose |
|------|---------|
| `Functions/check_tin_signup_status.sql` | PostgreSQL function for TIN signup status check |

Dev/seed SQL (`docs/dev-sql/`):
- `cusdec-child-cleanup.sql`, `cusdec-child-seed.sql`, `cusdec-ui-seed.sql`, `cusdec-ui-seed-cleanup.sql`

### Frontend Pages (`frontend/src/pages/`) — 23 files

| File | Lines |
|------|-------|
| `auth/Signup/SignupPage.jsx` | 868 |
| `auth/Login/LoginPage.jsx` | 541 |
| `auth/MasterActivation/MasterActivationPage.jsx` | 345 |
| `member/profile/ProfilePage.jsx` | 334 |
| `company/requests/MasterRequestDetailPage.jsx` | 412 |
| `company/requests/MasterRequestsPage.jsx` | 251 |
| `company/subscriptions/MasterSubscriptionsPage.jsx` | 257 |
| `company/subscriptions/MasterSubscriptionDetailPage.jsx` | 234 |
| `company/requests/MasterPlanPickerPage.jsx` | 245 |
| `company/requests/PlanCard.jsx` | 135 |
| `member/requests/NewRequestPage.jsx` | 211 |
| `member/requests/RequestsPage.jsx` | 205 |
| `member/requests/RequestDetailPage.jsx` | 175 |
| `member/notifications/NotificationsPage.jsx` | 159 |
| `member/subscriptions/SubscriptionsPage.jsx` | 144 |
| `member/support/SupportPage.jsx` | 202 |
| `company/CompanyDashboard.jsx` | 118 |
| `member/MemberDashboard.jsx` | 46 |
| `auth/HarbourScene.jsx` | 91 |
| `auth/AuthShell.jsx` | 32 |
| `portal/ComingSoon.jsx` | 16 |
| `auth/OtpVerification/OtpVerificationPage.jsx` | 14 (stub) |
| `auth/ForgotPassword/ForgotPasswordPage.jsx` | 5 (redirects to /login) |

### Frontend Components (`frontend/src/components/`) — 34 files

Key files:
| File | Lines |
|------|-------|
| `portal/PortalLayout.jsx` | 394 |
| `dashboard/BannerScene.jsx` | 176 |
| `ui/Modal.jsx` | 145 |
| `dashboard/SubscriptionQuota.jsx` | 91 |
| `ui/DotPagination.jsx` | 82 |
| `ui/Toast.jsx` | 76 |
| `dashboard/WeeklyComparison.jsx` | 72 |
| `support/renderAnswer.jsx` | 63 |
| (remaining 26 files all < 60 lines each) | |

### Frontend Features (`frontend/src/features/`) — 9 files

| File | Lines |
|------|-------|
| `cusdec/CusDecModal.jsx` | 947 |
| `cusdec/CusDecWorkspacePage.jsx` | 805 |
| `containers/ContainersPage.jsx` | 698 |
| `containers/ContainerModal.jsx` | 575 |
| `cusdec/FilterBar.jsx` | 315 |
| `cusdec/CusDecCard.jsx` | 274 |
| `cusdec/SubscriptionPickerPage.jsx` | 172 |
| `cusdec/SubscriptionStrip.jsx` | 91 |
| `cusdec/DisclaimDialog.jsx` | 45 |

### Contexts / Hooks / Lib (`frontend/src/`)

| File | Lines |
|------|-------|
| `contexts/AuthContext.jsx` | 42 |
| `contexts/AuthContext.js` | 3 |
| `contexts/useAuth.js` | 8 |
| `lib/api.js` | 81 |
| `lib/colomboTime.js` | 49 |
| `lib/useMediaQuery.js` | 16 |
| `lib/useNumericIdParam.js` | 10 |
| `lib/useDebounce.js` | 10 |
| `utils/passwordPolicy.js` | 14 |

### Styles (`frontend/src/**/*.css`) — 30 files, 6,447 lines total

Largest: `cusdec/cusdec.css` (1,904), `containers/containers.css` (591), `AuthShell.css` (508), `PortalLayout.css` (386), `dashboard.css` (297)

### Test Files (`backend/tests/`) — 21 files, 8,260 lines

| File | Lines |
|------|-------|
| `Cdns.Infrastructure.Tests/CusDecServiceTests.cs` | 2,361 |
| `Cdns.Infrastructure.Tests/ContainerServiceTests.cs` | 1,807 |
| `Cdns.Infrastructure.Tests/MasterSubscriptionRequestServiceTests.cs` | 678 |
| `Cdns.Infrastructure.Tests/MemberSubscriptionServiceTests.cs` | 567 |
| `Cdns.Infrastructure.Tests/Sync/CusDecSyncProcessorTests.cs` | 397 |
| `Cdns.Application.Tests/SubscriptionExpiryTests.cs` | 383 |
| `Cdns.Infrastructure.Tests/SubscriptionAccessServiceTests.cs` | 359 |
| `Cdns.Infrastructure.Tests/MasterSubscriptionServiceTests.cs` | 275 |
| `Cdns.Infrastructure.Tests/MemberSubscriptionRequestServiceTests.cs` | 252 |
| `Cdns.Infrastructure.Tests/ProfileServiceTests.cs` | 222 |
| `Cdns.Application.Tests/DashboardCalculatorTests.cs` | 170 |
| `Cdns.Infrastructure.Tests/NullCharacterQueryStringFilterTests.cs` | 166 |
| `Cdns.Infrastructure.Tests/UtcDateTimeOffsetInterceptorTests.cs` | 138 |
| `Cdns.Infrastructure.Tests/TestHelpers.cs` | 132 |
| `Cdns.Infrastructure.Tests/BusinessClockTests.cs` | 96 |
| `Cdns.Infrastructure.Tests/NotificationServiceTests.cs` | 94 |
| `Cdns.Infrastructure.Tests/DiTests.cs` | 65 |
| `Cdns.Infrastructure.Tests/SupportServiceTests.cs` | 47 |
| `Cdns.Application.Tests/SriLankaTimeTests.cs` | 37 |
| `Cdns.Domain.Tests/PlaceholderTests.cs` | 7 |
| `Cdns.Application.Tests/PlaceholderTests.cs` | 7 |

No frontend tests exist. Searched: `find ./frontend -name "*.test.*" -o -name "*.spec.*"` — zero results.

### Config Files

| File | Purpose |
|------|---------|
| `backend/src/Cdns.Api/appsettings.json` | Production defaults: logging, `Cdns:Storage:ProfileImagesPath`, `Cdns:Support:Phone` |
| `backend/src/Cdns.Api/appsettings.Development.example.json` | Example template (safe — no real secrets) |
| `backend/src/Cdns.Api/appsettings.Development.json` | **Gitignored local secrets** — NOT opened |
| `backend/src/Cdns.Api/Properties/launchSettings.json` | Dev launch profiles |
| `backend/src/Cdns.Worker/appsettings.json` | Worker appsettings |
| `backend/src/Cdns.Worker/appsettings.Development.example.json` | Worker example |
| `backend/src/Cdns.Worker/Properties/launchSettings.json` | Worker launch profiles |
| `frontend/vite.config.js` | Vite + react + svgr; proxy `/api` → `localhost:5030` |
| `frontend/package.json` | Frontend deps (see Section 2) |
| `frontend/.oxlintrc.json` | oxlint config |
| `docker-compose.yml` | Docker Compose (not opened) |
| `dotnet-tools.json` | Manifests `dotnet-ef` tool |
| `package.json` (root) | Tailwind CLI at repo root (separate from frontend) |

### CI Files

| File | Purpose |
|------|---------|
| `.github/workflows/ci.yml` | GitHub Actions: backend build+test + frontend build |

CI runs on `push`/`PR` to `main` and `Dev` branches (`.github/workflows/ci.yml:4-6`). Backend job spins up a Postgres 17 service (`cdns_test`) and runs `dotnet-ef database update` before tests (`.github/workflows/ci.yml:51-52`). Frontend job runs `npm ci && npm run build`.

### Docs (`docs/`)

| File | Lines |
|------|-------|
| `docs/analysis/cusdec-index-scan.md` | 759 |
| `docs/analysis/schema-reset-readiness.md` | 383 |
| `docs/auth-ui-audit.md` | 230 |
| `docs/fk-audit-report.md` | 208 |
| `docs/analysis/subscription-access-audit-2026-11-22.md` | 208 |
| `docs/parity/rewrite-asycuda-and-logic-inventory.md` | 199 |
| `docs/member-portal-readiness.md` | 193 |
| `docs/analysis/asycuda-sync-status-2026-11-22.md` | 184 |
| `docs/auth-ui-fixes-report.md` | 178 |

---

## Section 4 — Endpoint Table

### Auth Minimal-API Endpoints (`AuthEndpoints.cs` via `app.MapAuthEndpoints()`)

| Method | Route | File:line | Authorization | Frontend caller (file:line) |
|--------|-------|-----------|---------------|-----------------------------|
| POST | `/api/auth/login` | `AuthEndpoints.cs:16` | Anonymous (no RequireAuthorization) | `LoginPage.jsx:124` |
| GET | `/api/auth/me` | `AuthEndpoints.cs:34` | `.RequireAuthorization()` | `AuthContext.jsx:19` |
| POST | `/api/auth/logout` | `AuthEndpoints.cs:63` | Anonymous | `AuthContext.jsx:33` |
| POST | `/api/auth/master-activation/profile` | `AuthEndpoints.cs:84` | Anonymous | `MasterActivationPage.jsx:123` |
| POST | `/api/auth/master-activation/password` | `AuthEndpoints.cs:102` | Anonymous | `MasterActivationPage.jsx:157` |
| POST | `/api/auth/password-reset/forgot-password` | `AuthEndpoints.cs:124` | Anonymous | `LoginPage.jsx:167` |
| POST | `/api/auth/password-reset/verify-otp` | `AuthEndpoints.cs:132` | Anonymous | **none found** (see INV-3) |
| POST | `/api/auth/password-reset/reset-password` | `AuthEndpoints.cs:146` | Anonymous | `LoginPage.jsx:207` |

### Signup Controller (`SignupController.cs`, route: `api/[controller]` → `api/signup`)

| Method | Route | File:line | Authorization | Frontend caller (file:line) |
|--------|-------|-----------|---------------|-----------------------------|
| POST | `/api/signup/verify-tin` | `SignupController.cs:18` | Anonymous | `SignupPage.jsx:285` |
| POST | `/api/signup/register` | `SignupController.cs:32` | Anonymous | `SignupPage.jsx:324`, `SignupPage.jsx:380` |
| POST | `/api/signup/verify-otp` | `SignupController.cs:48` | Anonymous | `SignupPage.jsx:360` |
| POST | `/api/signup/set-password` | `SignupController.cs:63` | Anonymous | `SignupPage.jsx:411` |

### Member Controller (`MemberController.cs`, route: `api/member`, policy: `MemberOnly`)

| Method | Route | File:line | Authorization | Frontend caller (file:line) |
|--------|-------|-----------|---------------|-----------------------------|
| GET | `/api/member/dashboard-summary` | `MemberController.cs:29` | `MemberOnly` | `MemberDashboard.jsx:13` (via `useDashboardSummary`) |
| GET | `/api/member/notifications/unread-count` | `MemberController.cs:33` | `MemberOnly` | `PortalLayout.jsx:95` (via `portalKey=member`) |
| GET | `/api/member/subscriptions` | `MemberController.cs:38` | `MemberOnly` | `SubscriptionsPage.jsx:50` |
| GET | `/api/member/subscription-requests` | `MemberController.cs:43` | `MemberOnly` | `RequestsPage.jsx:57` |
| GET | `/api/member/subscription-requests/{id}` | `MemberController.cs:52` | `MemberOnly` | `RequestDetailPage.jsx:45` |
| GET | `/api/member/companies/lookup` | `MemberController.cs:61` | `MemberOnly` | `NewRequestPage.jsx:25` |
| POST | `/api/member/subscription-requests` | `MemberController.cs:71` | `MemberOnly` | `NewRequestPage.jsx:39` |
| POST | `/api/member/subscription-requests/{id}/cancel` | `MemberController.cs:89` | `MemberOnly` | `RequestDetailPage.jsx:55` |

### Company Controller (`CompanyController.cs`, route: `api/company`, policy: `MasterOnly`)

| Method | Route | File:line | Authorization | Frontend caller (file:line) |
|--------|-------|-----------|---------------|-----------------------------|
| GET | `/api/company/dashboard-summary` | `CompanyController.cs:19` | `MasterOnly` | `CompanyDashboard.jsx:49` (via `useDashboardSummary`) |
| GET | `/api/company/notifications/unread-count` | `CompanyController.cs:23` | `MasterOnly` | `PortalLayout.jsx:95` (via `portalKey=company`) |

### Master Controller (`MasterController.cs`, route: `api/master`, policy: `MasterOnly`)

| Method | Route | File:line | Authorization | Frontend caller (file:line) |
|--------|-------|-----------|---------------|-----------------------------|
| GET | `/api/master/subscription-requests` | `MasterController.cs:27` | `MasterOnly` | `MasterRequestsPage.jsx:59` |
| GET | `/api/master/subscription-requests/pending` | `MasterController.cs:42` | `MasterOnly` | **none found** (see INV-4) |
| POST | `/api/master/subscription-requests` | `MasterController.cs:56` | `MasterOnly` | `CompanyDashboard.jsx:58` |
| GET | `/api/master/subscription-requests/{id}` | `MasterController.cs:73` | `MasterOnly` | `MasterRequestDetailPage.jsx:72` |
| POST | `/api/master/subscription-requests/{id}/reject` | `MasterController.cs:81` | `MasterOnly` | `MasterRequestDetailPage.jsx:109` |
| GET | `/api/master/subscription-requests/{id}/plans` | `MasterController.cs:98` | `MasterOnly` | `MasterPlanPickerPage.jsx:136`, `MasterRequestDetailPage.jsx:79`, `MasterRequestDetailPage.jsx:99` |
| POST | `/api/master/subscription-requests/{id}/approve` | `MasterController.cs:107` | `MasterOnly` | `MasterRequestDetailPage.jsx:132` |
| GET | `/api/master/subscriptions` | `MasterController.cs:131` | `MasterOnly` | `MasterSubscriptionsPage.jsx:63` |
| GET | `/api/master/subscriptions/{id}` | `MasterController.cs:145` | `MasterOnly` | `MasterSubscriptionDetailPage.jsx:56`, `MasterRequestDetailPage.jsx:139` |
| POST | `/api/master/subscriptions/{id}/deactivate` | `MasterController.cs:153` | `MasterOnly` | `MasterSubscriptionDetailPage.jsx:68` |

### MemberProfile Controller (`MemberProfileController.cs`, routes: `api/member/profile` AND `api/company/profile`, policy: `MemberOrMaster`)

| Method | Route | File:line | Authorization | Frontend caller (file:line) |
|--------|-------|-----------|---------------|-----------------------------|
| GET | `/api/member/profile` (or `/api/company/profile`) | `MemberProfileController.cs:24` | `MemberOrMaster` | `ProfilePage.jsx:52` (uses `base=/api/${portal}/profile`) |
| POST | `/api/member/profile/change-password` (or company) | `MemberProfileController.cs:30` | `MemberOrMaster` | `ProfilePage.jsx:224` |
| PUT | `/api/member/profile/notification-email` (or company) | `MemberProfileController.cs:48` | `MemberOrMaster` | `ProfilePage.jsx:278` |
| POST | `/api/member/profile/photo` (or company) | `MemberProfileController.cs:63` | `MemberOrMaster` | `ProfilePage.jsx:122` |
| GET | `/api/member/profile/photo` (or company) | `MemberProfileController.cs:85` | `MemberOrMaster` | `PortalLayout.jsx:321` (img src, not api helper) |
| DELETE | `/api/member/profile/photo` (or company) | `MemberProfileController.cs:97` | `MemberOrMaster` | `ProfilePage.jsx:141` |

### MemberNotifications Controller (`MemberNotificationsController.cs`, routes: `api/member/notifications` AND `api/company/notifications`, policy: `MemberOrMaster`)

| Method | Route | File:line | Authorization | Frontend caller (file:line) |
|--------|-------|-----------|---------------|-----------------------------|
| GET | `/api/member/notifications` (or company) | `MemberNotificationsController.cs:23` | `MemberOrMaster` | `NotificationsPage.jsx:39` |
| POST | `/api/member/notifications/mark-all-read` (or company) | `MemberNotificationsController.cs:31` | `MemberOrMaster` | `NotificationsPage.jsx:55` |

### MemberSupport Controller (`MemberSupportController.cs`, routes: `api/member/support` AND `api/company/support`, policy: `MemberOrMaster`)

| Method | Route | File:line | Authorization | Frontend caller (file:line) |
|--------|-------|-----------|---------------|-----------------------------|
| GET | `/api/member/support` (or company) | `MemberSupportController.cs:29` | `MemberOrMaster` | `SupportPage.jsx:38` |

### CusDec Controller (`CusDecController.cs`, route: `api/cusdec`, policy: `MemberOrMaster`)

| Method | Route | File:line | Authorization | Frontend caller (file:line) |
|--------|-------|-----------|---------------|-----------------------------|
| GET | `/api/cusdec/subscriptions` | `CusDecController.cs:30` | `MemberOrMaster` | `cusdecApi.js:3` → `SubscriptionPickerPage.jsx:6` |
| GET | `/api/cusdec/{subId}` | `CusDecController.cs:35` | `MemberOrMaster` | `cusdecApi.js:7` → `CusDecWorkspacePage.jsx` |
| GET | `/api/cusdec/{subId}/cusdecs` | `CusDecController.cs:43` | `MemberOrMaster` | `cusdecApi.js:9` → `CusDecWorkspacePage.jsx` |
| GET | `/api/cusdec/{subId}/offices` | `CusDecController.cs:66` | `MemberOrMaster` | `cusdecApi.js:13` → `FilterBar.jsx` |
| POST | `/api/cusdec/{subId}/cusdecs/{id}/acknowledge` | `CusDecController.cs:74` | `MemberOrMaster` | `cusdecApi.js:16` → `CusDecModal.jsx` |
| POST | `/api/cusdec/{subId}/cusdecs/{id}/disclaim` | `CusDecController.cs:79` | `MemberOrMaster` | `cusdecApi.js:19` → `CusDecModal.jsx` |
| POST | `/api/cusdec/{subId}/cusdecs/{id}/complete` | `CusDecController.cs:84` | `MemberOrMaster` | `cusdecApi.js:22` → `CusDecModal.jsx` |
| POST | `/api/cusdec/{subId}/cusdecs/{id}/reopen` | `CusDecController.cs:89` | `MemberOrMaster` | `cusdecApi.js:25` → `CusDecModal.jsx` |
| GET | `/api/cusdec/{subId}/cusdecs/{id}` | `CusDecController.cs:94` | `MemberOrMaster` | `cusdecApi.js:28` → `CusDecModal.jsx` |
| GET | `/api/cusdec/{subId}/cusdecs/{id}/timeline` | `CusDecController.cs:102` | `MemberOrMaster` | `cusdecApi.js:31` → `CusDecModal.jsx` |

### Container Controller (`ContainerController.cs`, route: `api/cusdec`, policy: `MemberOrMaster`)

| Method | Route | File:line | Authorization | Frontend caller (file:line) |
|--------|-------|-----------|---------------|-----------------------------|
| GET | `/api/cusdec/{subId}/containers` | `ContainerController.cs:31` | `MemberOrMaster` | `containersApi.js:4` → `ContainersPage.jsx` |
| GET | `/api/cusdec/{subId}/containers/{containerId}` | `ContainerController.cs:48` | `MemberOrMaster` | `containersApi.js:7` → `ContainerModal.jsx` |
| GET | `/api/cusdec/{subId}/containers/{containerId}/status` | `ContainerController.cs:56` | `MemberOrMaster` | `containersApi.js:10` → `ContainersPage.jsx` |

### Dev Endpoints (`DevSubscriptionEndpoints.cs`, Development-only, policy: `RequireAuthorization()`)

| Method | Route | File:line | Authorization | Frontend caller |
|--------|-------|-----------|---------------|-|
| POST | `/api/dev/subscriptions/rekey` | `DevSubscriptionEndpoints.cs:20` | RequireAuthorization (any authenticated user) | none found (dev maintenance only) |

### Infrastructure Endpoints

| Method | Route | File:line | Authorization | Frontend caller |
|--------|-------|-----------|---------------|-|
| GET | `/health` | `Program.cs:141` | None | none found |

---

## Section 5 — Unmatched Calls

### Backend endpoints with no frontend caller

| Endpoint | Notes |
|----------|-------|
| `POST /api/auth/password-reset/verify-otp` (`AuthEndpoints.cs:132`) | Backend exists; LoginPage skips this step — OTP is submitted directly with the new password in one call to `reset-password`. See INV-3. |
| `GET /api/master/subscription-requests/pending` (`MasterController.cs:42`) | Backend exists; frontend `MasterRequestsPage.jsx` only calls the non-pending list endpoint, using a `status` filter param. No frontend page calls the `/pending` route directly. See INV-4. |
| ~~`POST /api/master/subscription-requests/{id}/approve`~~ | Caller confirmed at `MasterRequestDetailPage.jsx:132`. Not unmatched. |
| `POST /api/dev/subscriptions/rekey` | Dev-only maintenance, intentionally no UI. |
| `GET /health` | Infrastructure, no UI caller expected. |

### Frontend API calls that match no backend endpoint

Searched all `apiGet`, `apiPost`, `apiPut`, `apiDelete`, `apiUpload` calls. All frontend calls map to known backend endpoints. No unmatched frontend calls found.

---

## Section 6 — Startup

### Middleware Order (`Program.cs`)

```
1.  UseForwardedHeaders (Program.cs:114) — X-Forwarded-For / Proto
2.  UseCors("AllowVite") (Program.cs:116) — CORS: http://localhost:5173 only
3.  UseRouting (Program.cs:118)
4.  UseAuthentication (Program.cs:119) — SessionCookieAuthHandler
5.  UseAuthorization (Program.cs:120)
6.  MapControllers (Program.cs:122) — MVC controllers registered
7.  [Development only] Seed data, MapOpenApi, MapDevSubscriptionEndpoints (Program.cs:124-137)
8.  UseHttpsRedirection (Program.cs:139) ← INV-1: placed AFTER MapControllers
9.  MapHealthChecks("/health") (Program.cs:141)
10. MapAuthEndpoints (Program.cs:142) — Minimal-API auth endpoints
```

**INV-1 (Medium):** `UseHttpsRedirection` is registered at line 139 — after `MapControllers` (line 122) and after `MapHealthChecks`/`MapAuthEndpoints` (lines 141-142). In ASP.NET Core, terminal middleware and endpoint mapping need HTTPS redirect BEFORE `MapControllers` / endpoint mapping to redirect all controller traffic. As placed, the redirect middleware is part of the pipeline but endpoints added before it are already terminal routes, so HTTPS redirect may not apply consistently. Typically `UseHttpsRedirection` should come before `UseRouting`.

### DI Registrations with Lifetimes (`DependencyInjection.cs` + `Program.cs`)

| Service | Implementation | Lifetime |
|---------|---------------|----------|
| `ICurrentUser` | `CurrentUser` | Scoped (`Program.cs:18`) |
| `IMemoryCache` | built-in | Singleton (`Program.cs:19`) |
| `IHttpContextAccessor` | built-in | Singleton (`Program.cs:17`) |
| `UtcDateTimeOffsetInterceptor` | self | Singleton |
| `UtcDateTimeOffsetCommandInterceptor` | self | Singleton |
| `CdnsDbContext` | EF Core | Scoped |
| `IPasswordHasher` | `Pbkdf2PasswordHasher` | Singleton |
| `ISignupService` | `SignupService` | Scoped |
| `IEregService` | `FakeEregService` (Development) / `EregService` (configured) / `ClosedEregService` | Scoped; `EregService` is a typed HTTP client (transient) |
| `IEmailService` | `LoggingEmailService` | Scoped |
| `IAuthResultIssuer` | `MemberLoginSessionIssuer` | Scoped |
| `ILoginService` | `LoginService` | Scoped |
| `IMasterActivationService` | `MasterActivationService` | Scoped |
| `IPasswordResetService` | `PasswordResetService` | Scoped |
| `IAsycudaSyncService` | `AsycudaSyncService` | Scoped |
| `CusDecSyncProcessor` | self | Scoped |
| `IMemberDashboardService` | `MemberDashboardService` | Scoped |
| `ICompanyDashboardService` | `CompanyDashboardService` | Scoped |
| `IMemberSubscriptionService` | `MemberSubscriptionService` | Scoped |
| `IMemberSubscriptionRequestService` | `MemberSubscriptionRequestService` | Scoped |
| `IBusinessClock` | `ColomboBusinessClock` | Singleton |
| `IMemberSubscriptionKeyService` | `MemberSubscriptionKeyService` | Scoped |
| `ISubscriptionAccessService` | `SubscriptionAccessService` | Scoped |
| `IMasterSubscriptionRequestService` | `MasterSubscriptionRequestService` | Scoped |
| `IMasterSubscriptionService` | `MasterSubscriptionService` | Scoped |
| `CusDecSubscriptionScope` | self | Scoped |
| `ICusDecService` | `CusDecService` | Scoped |
| `IContainerService` | `ContainerService` | Scoped |
| `INotificationService` | `NotificationService` | Scoped |
| `SupportContentCache` | self | **Singleton** |
| `ISupportService` | `SupportService` | Scoped |
| `IProfileImageStorage` | `FileSystemProfileImageStorage` | **Singleton** |
| `IProfileService` | `ProfileService` | Scoped |

### Startup Validation

1. **Config fail-fast (secrets):** `Program.cs:49-53` — throws `InvalidOperationException` at startup if `Cdns:MemberSubscriptionSecret` is absent.
2. **Profile image storage probe:** `Program.cs:62-88` — creates directory and writes a probe file at startup; throws if the path is unwritable.
3. **Connection string:** `DependencyInjection.cs:37-39` — throws if `ConnectionStrings:Default` is absent.
4. **AsycudaDb connection string:** `AsycudaSyncService.cs:14-17` — throws at construction if `AsycudaDb` is absent (lazy, on first Worker use).

### Development-only Features

| Feature | Location |
|---------|----------|
| Seeding (`AuthSeedData`, `MemberPortalSeedData`) | `Program.cs:126-131` — runs at startup in Development |
| `app.MapOpenApi()` (Swagger) | `Program.cs:199` |
| `MapDevSubscriptionEndpoints()` | `Program.cs:136` — registers `/api/dev/subscriptions/rekey` |
| `IEregService` = `FakeEregService` | `EregSetup.cs` — Development only; no setting enables it elsewhere |

---

## Section 7 — 15 Largest Hand-Written Source Files

| Rank | File | Lines |
|------|------|-------|
| 1 | `backend/tests/Cdns.Infrastructure.Tests/CusDecServiceTests.cs` | 2,361 |
| 2 | `frontend/src/features/cusdec/cusdec.css` | 1,904 |
| 3 | `backend/tests/Cdns.Infrastructure.Tests/ContainerServiceTests.cs` | 1,807 |
| 4 | `backend/src/Cdns.Infrastructure/Services/Cusdec/CusDecService.cs` | 951 |
| 5 | `frontend/src/features/cusdec/CusDecModal.jsx` | 947 |
| 6 | `frontend/src/pages/auth/Signup/SignupPage.jsx` | 868 |
| 7 | `frontend/src/features/cusdec/CusDecWorkspacePage.jsx` | 805 |
| 8 | `frontend/src/features/containers/ContainersPage.jsx` | 698 |
| 9 | `backend/tests/Cdns.Infrastructure.Tests/MasterSubscriptionRequestServiceTests.cs` | 678 |
| 10 | `frontend/src/features/containers/containers.css` | 591 |
| 11 | `frontend/src/features/containers/ContainerModal.jsx` | 575 |
| 12 | `backend/tests/Cdns.Infrastructure.Tests/MemberSubscriptionServiceTests.cs` | 567 |
| 13 | `frontend/src/pages/auth/Login/LoginPage.jsx` | 541 |
| 14 | `backend/src/Cdns.Infrastructure/Persistence/Seed/MemberPortalSeedData.cs` | 537 |
| 15 | `frontend/src/pages/auth/AuthShell.css` | 508 |

---

## Findings

### INV-1 — Medium — `UseHttpsRedirection` placed after endpoint mapping — CONFIRMED

**File:** `backend/src/Cdns.Api/Program.cs:139`

`app.UseHttpsRedirection()` is called at line 139, after `app.MapControllers()` (line 122), `app.MapHealthChecks()` (line 141 — also after, but already registered via endpoints), and `app.MapAuthEndpoints()` (line 142). The Microsoft-recommended middleware order places `UseHttpsRedirection` before `UseRouting` and `MapControllers`. As placed, HTTP→HTTPS redirect may not fire for requests that have already been claimed by an endpoint. In production behind a TLS-terminating proxy, this may be benign (the proxy enforces HTTPS), but it is still a deviation from the documented ordering and could cause intermittent issues in edge cases or during local testing without a proxy.

```csharp
// Program.cs:122-144
app.MapControllers();

if (app.Environment.IsDevelopment())
{
    ...
    app.MapDevSubscriptionEndpoints();
}

app.UseHttpsRedirection(); // ← line 139: too late

app.MapHealthChecks("/health");
app.MapAuthEndpoints();
```

---

### INV-2 — Low — No `.sln` file — CONFIRMED

**Searched:** `find . -name "*.sln"` — zero results.

No solution file exists. The backend has 8 projects with cross-project references but no `.sln` to group them. IDE navigation and CI tooling (`dotnet build`, `dotnet test`) currently work by operating from the `backend/` directory, but tooling that expects a `.sln` (e.g. Visual Studio, some CI templates) will not discover the projects automatically.

---

### INV-3 — Medium — Backend `password-reset/verify-otp` endpoint has no frontend caller — CONFIRMED

**Backend:** `AuthEndpoints.cs:132` — `POST /api/auth/password-reset/verify-otp`  
**Frontend search:** `grep -rn "password-reset/verify-otp" ./frontend/src` — zero results.

The LoginPage implements a combined flow: user enters OTP + new password on the same screen and calls only `reset-password`. The backend's separate `verify-otp` step is never called. This endpoint is dead from the frontend's perspective. There is no functional bug (the `reset-password` endpoint validates the OTP inline anyway), but the unused endpoint represents dead code on the backend.

---

### INV-4 — Low — `GET /api/master/subscription-requests/pending` has no frontend caller — CONFIRMED

**Backend:** `MasterController.cs:42`  
**Frontend search:** `grep -rn "subscription-requests/pending" ./frontend/src` — zero results.

The frontend `MasterRequestsPage.jsx` achieves the same result by passing `status=1` (or similar pending status) as a query param to the general list endpoint. The `/pending` sub-route is a convenience endpoint with no current consumer.

---

### INV-5 — RESOLVED — `POST /api/master/subscription-requests/{id}/approve` has a frontend caller — CONFIRMED

**Backend:** `MasterController.cs:107`  
**Frontend:** `MasterRequestDetailPage.jsx:132-133` — `apiPost(\`/api/master/subscription-requests/${id}/approve\`, ...)`. Caller confirmed; not an unmatched endpoint.

---

### INV-6 — Low — Frontend has no TypeScript — CONFIRMED

The frontend uses `.jsx` / `.js` throughout with no `.ts` / `.tsx` files. No `tsconfig.json` exists. This is an intentional choice but means no compile-time type checking on the frontend.

---

### INV-7 — Low — `OtpVerificationPage.jsx` and `ForgotPasswordPage.jsx` are stubs — CONFIRMED

**`OtpVerificationPage.jsx:3`:** `// Stub — to be implemented.` — renders a placeholder  
**`ForgotPasswordPage.jsx:3`:** Immediately `<Navigate to="/login" replace />` — the forgot-password flow is entirely handled inside `LoginPage.jsx`

Both pages are routed in `App.jsx` but are either empty stubs or redirect shims. The `/otp-verification` route renders a non-functional form.

---

### INV-8 — Low — Root `package.json` Tailwind CLI not connected to Vite frontend — CONFIRMED

**`package.json` (root):** tailwindcss 4.3.3, autoprefixer 10.6.2, `@tailwindcss/cli`  
**`frontend/package.json`:** No tailwind dependency.  
**`frontend/vite.config.js`:** No tailwind plugin.

The Tailwind CLI at the repo root appears unused or is a leftover. The frontend uses plain CSS files and CSS custom properties (`tokens.css`) with no Tailwind class usage visible in the JSX files.

---

## Coverage Table

| File | Lines | Read | Reason if not full |
|------|-------|------|-------------------|
| `backend/src/Cdns.Api/Program.cs` | 144 | Full | |
| `backend/src/Cdns.Api/Cdns.Api.csproj` | 32 | Full | |
| `backend/src/Cdns.Application/Cdns.Application.csproj` | 15 | Full | |
| `backend/src/Cdns.Domain/Cdns.Domain.csproj` | 12 | Full | |
| `backend/src/Cdns.Infrastructure/Cdns.Infrastructure.csproj` | 46 | Full | |
| `backend/src/Cdns.Worker/Cdns.Worker.csproj` | 25 | Full | |
| `backend/tests/Cdns.Application.Tests/Cdns.Application.Tests.csproj` | (combined) | Full | |
| `backend/tests/Cdns.Domain.Tests/Cdns.Domain.Tests.csproj` | | Full | |
| `backend/tests/Cdns.Infrastructure.Tests/Cdns.Infrastructure.Tests.csproj` | | Full | |
| `backend/src/Cdns.Infrastructure/DependencyInjection.cs` | 88 | Full | |
| `backend/src/Cdns.Api/Controllers/MasterController.cs` | 174 | Full | |
| `backend/src/Cdns.Api/Controllers/MemberController.cs` | 105 | Full | |
| `backend/src/Cdns.Api/Controllers/SignupController.cs` | 78 | Full | |
| `backend/src/Cdns.Api/Controllers/CusDecController.cs` | 144 | Full | |
| `backend/src/Cdns.Api/Controllers/ContainerController.cs` | 80 | Full | |
| `backend/src/Cdns.Api/Controllers/MemberProfileController.cs` | 106 | Full | |
| `backend/src/Cdns.Api/Controllers/MemberNotificationsController.cs` | 33 | Full | |
| `backend/src/Cdns.Api/Controllers/MemberSupportController.cs` | 35 | Full | |
| `backend/src/Cdns.Api/Controllers/CompanyController.cs` | 27 | Full | |
| `backend/src/Cdns.Api/Endpoints/Auth/AuthEndpoints.cs` | 163 | Full | |
| `backend/src/Cdns.Api/Endpoints/Auth/AuthRequestModels.cs` | 17 | Full | |
| `backend/src/Cdns.Api/Endpoints/Dev/DevSubscriptionEndpoints.cs` | 42 | Full | |
| `backend/src/Cdns.Api/Endpoints/Subscriptions/SubscriptionAccessProblem.cs` | 52 | Full | |
| `backend/src/Cdns.Api/Authentication/SessionCookieAuthHandler.cs` | 64 | Full | |
| `backend/src/Cdns.Api/Authentication/CurrentUser.cs` | 59 | Full | |
| `backend/src/Cdns.Api/Filters/NullCharacterQueryStringFilter.cs` | 50 | Full | |
| `backend/src/Cdns.Infrastructure/Persistence/CdnsDbContext.cs` | 88 | Full | |
| `backend/src/Cdns.Worker/Worker.cs` | 97 | Full | |
| `backend/src/Cdns.Worker/Program.cs` | 9 | Full | |
| `backend/src/Cdns.Infrastructure/ExternalServices/AsycudaSyncService.cs` | 200 | Partial (first 30 lines) | Inventory only; full review deferred |
| `backend/src/Cdns.Api/appsettings.json` | 17 | Full | |
| `.github/workflows/ci.yml` | 82 | Full | |
| `frontend/package.json` | 25 | Full | |
| `frontend/vite.config.js` | 42 | Full | |
| `package.json` (root) | 11 | Full | |
| `frontend/src/lib/api.js` | 81 | Full | |
| `frontend/src/contexts/AuthContext.jsx` | 42 | Full | |
| `frontend/src/contexts/AuthContext.js` | 3 | Full | |
| `frontend/src/contexts/useAuth.js` | 8 | Full | |
| `frontend/src/App.jsx` | 152 | Partial (first 60 lines + route section) | Routing structure captured; full review deferred |
| `frontend/src/features/cusdec/cusdecApi.js` | 31 | Full | |
| `frontend/src/features/containers/containersApi.js` | 10 | Full | |
| `frontend/src/components/dashboard/useDashboardSummary.js` | 22 | Full | |
| `frontend/src/pages/member/profile/ProfilePage.jsx` | 334 | Partial (first 50 lines + grep) | Inventory: API calls captured; full review deferred |
| `frontend/src/pages/member/notifications/NotificationsPage.jsx` | 159 | Partial (grep) | Inventory: API calls captured; full review deferred |
| `frontend/src/pages/member/support/SupportPage.jsx` | 202 | Partial (grep) | API call captured; full review deferred |
| `frontend/src/pages/auth/Login/LoginPage.jsx` | 541 | Partial (lines 180-224 + grep) | Password-reset flow verified; full review deferred |
| `frontend/src/pages/auth/OtpVerification/OtpVerificationPage.jsx` | 14 | Full | |
| `frontend/src/pages/auth/ForgotPassword/ForgotPasswordPage.jsx` | 5 | Full | |
| `frontend/src/pages/company/CompanyDashboard.jsx` | 118 | Partial (grep) | API calls captured |
| `frontend/src/pages/company/requests/MasterRequestsPage.jsx` | 251 | Partial (grep) | API calls captured |
| `frontend/src/pages/company/requests/MasterRequestDetailPage.jsx` | 412 | Partial (grep) | API calls captured |
| `frontend/src/pages/company/requests/MasterPlanPickerPage.jsx` | 245 | Partial (grep) | API calls captured |
| `frontend/src/pages/company/subscriptions/MasterSubscriptionsPage.jsx` | 257 | Partial (grep) | API calls captured |
| `frontend/src/pages/company/subscriptions/MasterSubscriptionDetailPage.jsx` | 234 | Partial (grep) | API calls captured |
| `frontend/src/pages/member/requests/NewRequestPage.jsx` | 211 | Partial (grep) | API calls captured |
| `frontend/src/pages/member/requests/RequestsPage.jsx` | 205 | Partial (grep) | API calls captured |
| `frontend/src/pages/member/requests/RequestDetailPage.jsx` | 175 | Partial (grep) | API calls captured |
| `frontend/src/pages/member/subscriptions/SubscriptionsPage.jsx` | 144 | Partial (grep) | API call captured |
| `frontend/src/components/portal/PortalLayout.jsx` | 394 | Partial (grep) | Notification + photo calls captured |
| **Migration files (4)** | n/a | Not read | Audit rules: names only |
| All entity files (48) | 987 total | Not read | Names from `find`; contents not needed for inventory |
| All EF config files (48) | 1,722 total | Not read | Names from `find`; contents not needed for inventory |
| All service files (27) | 4,352 total | Not read (names from `find`) | Deep review in later parts |
| All test files (21) | 8,260 total | Not read | Deep review in later parts |
| `backend/src/Cdns.Api/appsettings.Development.json` | n/a | Not read | Audit rule 5: no real .env / appsettings.Development.json |
| `docker-compose.yml` | n/a | Not read | Not needed for inventory |

---

*End of 00-inventory.md. This file covers Part 1 of the audit.*
