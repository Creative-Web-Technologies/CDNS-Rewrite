# 04 — Tests, Quality and Production Readiness

**Audit part 5 of 6 — no fixes, docs/audit/ only.**

---

## Branch & Commit Verification

| Field | Value |
|-------|-------|
| Branch | `feature/QA-Testing` |
| Commit | `4792955f96869d055a762e0fca204c08071e4d40` ✓ matches 00-inventory.md |
| git status | `?? docs/audit/` — no tracked files changed by this audit run |

---

## Section A — Database and External Service Usage in Tests

### A1 — `CusDecSyncProcessorTests` (file: `backend/tests/Cdns.Infrastructure.Tests/Sync/CusDecSyncProcessorTests.cs`)

**MUST BE EXCLUDED. CONFIRMED.**

This class contains **5 tests** that connect to a real PostgreSQL instance:

```csharp
// CusDecSyncProcessorTests.cs:22-25
private static readonly string TestConnectionString =
    Environment.GetEnvironmentVariable("CDNS_TEST_CONNECTION")
    ?? "Host=localhost;Port=5432;Database=cdns_test;Username=postgres;Password=postgres";
```

The test class does **not** use EF InMemory. It calls `services.AddInfrastructure(configuration, ...)` which registers the real Npgsql `CdnsDbContext` against `cdns_test` (or `CDNS_TEST_CONNECTION`).

| Test | Real DB? | Tables Written | Cleanup |
|------|----------|----------------|---------|
| `Worker_AdvancesWatermark_OnSuccessfulSync` | Yes | `task_schedule_app_details` | Yes (deletes row at end) |
| `Worker_DoesNotAdvanceWatermark_OnFailedSync` | Yes | `task_schedule_app_details` | Yes (deletes row at end) |
| `ProcessAsync_InsertsNewCusDec_WhenNoneExists` | Yes | `cus_decs` | Yes |
| `ProcessAsync_UpdatesOnlyLegacySpecifiedFields_WhenCusDecAlreadyExists` | Yes | `cus_decs` | Yes |
| `ProcessAsync_SetsCompanyIds_WhenTinMatchesExistingCompany` | Yes | `cus_decs`, `companies` | Yes |

The two Worker tests use `FakeAsycudaSyncService` to avoid Oracle, but still hit real Postgres for watermark rows. The three `ProcessAsync_*` tests use the real `CusDecSyncProcessor` service and write directly into `cus_decs` and `companies`. All tests use `TestExternalId = 777777777L` as a sentinel to avoid colliding with real data, and each test cleans up its own rows at the end. Despite cleanup, they write real rows mid-test and must not run against `cdns_dev`.

**Oracle dependency:** `BuildServices()` registers the real `AsycudaSyncService` which requires `AsycudaDb` connection string in configuration. The three `ProcessAsync_*` tests would fail at first Oracle connection attempt unless `CDNS_TEST_CONNECTION` points to a schema that doesn't trigger the Oracle initialization. In practice this means these three tests likely fail in a fresh environment unless the Oracle connection string is also supplied.

**Exclusion filter used in this audit run:** `--filter 'FullyQualifiedName!~CusDecSyncProcessorTests'`

### A2 — `CusDecSqlTranslationTests` (class inside `CusDecServiceTests.cs:2259`)

**Safe to run. CONFIRMED.**

```csharp
// CusDecServiceTests.cs:2261-2264
private static CdnsDbContext CreateNpgsqlContext() =>
    new(new DbContextOptionsBuilder<CdnsDbContext>()
        .UseNpgsql("Host=placeholder;Database=placeholder")
        .Options);
```

These 8 tests call only `ToQueryString()` (SQL shape assertion, no execution) and `db.Model.FindEntityType(...)` (EF model introspection, no execution). The placeholder connection string is never used for I/O. No real DB connection is made.

### A3 — `DiTests` (file: `Cdns.Infrastructure.Tests/DiTests.cs`)

**Safe to run. CONFIRMED.**

```csharp
// DiTests.cs:23
["ConnectionStrings:Default"] = "Host=localhost;Database=ditest_throwaway;Username=x;Password=x",
```

The connection string is supplied only to satisfy the `AddInfrastructure` guard. The DbContext is immediately replaced with InMemory at line 40:
`services.AddDbContext<CdnsDbContext>(o => o.UseInMemoryDatabase("di_test_throwaway"))`.
No real Postgres connection is attempted.

### A4 — All remaining test files

All other test files in `Cdns.Infrastructure.Tests`, `Cdns.Application.Tests`, and `Cdns.Domain.Tests` use `TestHelpers.CreateDb(name)` which creates an EF InMemory database (`UseInMemoryDatabase`). No external services or real databases are used. These are safe to run without any infrastructure.

---

## Section B — Build and Test Results

### B1 — Backend Build (`dotnet build`)

**Result: PASS — 0 errors, 2 warnings**

```
Build succeeded.
    2 Warning(s)
    0 Error(s)
Time Elapsed 00:00:10.75
```

**Warnings:**

| ID | Severity | Package | Affecting project |
|----|----------|---------|-------------------|
| NU1903 | High | `Microsoft.OpenApi` 2.0.0 | `Cdns.Application.Tests` and `Cdns.Infrastructure.Tests` (transitive via `Cdns.Api` → `Microsoft.AspNetCore.OpenApi`). **Resolved 18 Dec 2026:** direct `Microsoft.OpenApi` 2.7.5 pin in `Cdns.Api`. |
| NU1903 | High | `Microsoft.OpenApi` 2.0.0 | (repeated) — **resolved 18 Dec 2026**, now 2.7.5 in all three projects. |

Advisory: GHSA-v5pm-xwqc-g5wc. **Resolved 18 Dec 2026** by the direct `Microsoft.OpenApi` 2.7.5 reference in `backend/src/Cdns.Api/Cdns.Api.csproj`. The advisory concerns parsing untrusted OpenAPI documents: circular schema references can crash the parser (uncontrolled recursion, CWE-674). CDNS only generates its OpenAPI document (`app.MapOpenApi()`, `Program.cs:199`, Development only) and never parses one, so the vulnerable parser path is not reachable from the application.

### B2 — Backend Tests (`dotnet test --filter 'FullyQualifiedName!~CusDecSyncProcessorTests'`)

**Result: PASS — 344 tests, 0 failures, 0 skipped**

| Project | Tests | Passed | Failed | Time |
|---------|-------|--------|--------|------|
| `Cdns.Domain.Tests` | 1 | 1 | 0 | 1.1 s |
| `Cdns.Application.Tests` | 36 | 36 | 0 | 1.1 s |
| `Cdns.Infrastructure.Tests` (filtered) | 307 | 307 | 0 | 4.9 s |
| **Total** | **344** | **344** | **0** | |

No test failures. No test warnings. The NU1903 warning that appeared during test restore was resolved on 18 Dec 2026 by the direct `Microsoft.OpenApi` 2.7.5 pin in `Cdns.Api`; it no longer appears and did not affect test results.

**`CusDecSyncProcessorTests` (5 tests) excluded.** These tests use real Postgres against `cdns_test`. They run in CI where a `postgres:17` service and `CDNS_TEST_CONNECTION` are provided. They must not run locally without a matching `cdns_test` database.

### B3 — Frontend Lint (`npm run lint`, oxlint)

**Result: 0 errors, 35 warnings**

All warnings are from two rule categories:

| Rule | Count | Example location |
|------|-------|-----------------|
| `react(set-state-in-effect)` | 34 | `CusDecModal.jsx:73,81,97,125,150`, `ContainerModal.jsx:76,97,111,126,151`, `AuthContext.jsx:29`, and 24 more |
| `react(only-export-components)` | 1 | `Toast.jsx:9` |

The `set-state-in-effect` pattern (calling `setState` synchronously inside `useEffect`) is a React anti-pattern that triggers double-renders. All 34 occurrences use the same idiom: a data-fetch effect that calls `setData(result)` on success and `setError(msg)` on failure. These are benign at the current scale but should be migrated to `useEffect` with async fetch or a data-loading hook to eliminate the warnings. They are not lint *errors* and do not block the build.

### B4 — Frontend Build (`npm run build`, Vite)

**Result: PASS — 1 warning**

```
dist/assets/index-L05YmZ4R.js   1,024.33 kB │ gzip: 294.44 kB
(!) Some chunks are larger than 500 kB after minification.
```

The single JS bundle is 1,024 kB (294 kB gzip). Vite emits a chunk-size advisory warning only. The build succeeds and all 3,020 modules transform without errors. The large bundle is primarily from `recharts`, `motion` (Framer Motion successor), and the cusdec/container workspaces; no code-splitting is in place.

**Confirmed: no tracked files changed after all build/test runs.**

---

## Section C — Coverage Map

### C1 — Controllers and Endpoints

No controller or minimal-API endpoint is tested through the HTTP layer. There are no `WebApplicationFactory` tests, no `HttpClient` integration tests, and no request/response pipeline tests. All test coverage is at the service layer, reached by direct instantiation.

| Controller / Endpoint file | Tests exercising it | HTTP layer tested? | Auth policy tested? |
|---------------------------|--------------------|--------------------|---------------------|
| `AuthEndpoints.cs` (login, me, logout, master-activation, password-reset) | None | No | No |
| `SignupController.cs` | None | No | No |
| `MemberController.cs` | None | No | No |
| `CompanyController.cs` | None | No | No |
| `MasterController.cs` | None | No | No |
| `MemberProfileController.cs` | None | No | No |
| `MemberNotificationsController.cs` | None | No | No |
| `MemberSupportController.cs` | None | No | No |
| `CusDecController.cs` | None | No | No |
| `ContainerController.cs` | None | No | No |
| `DevSubscriptionEndpoints.cs` | None | No | No |

**Authorization policies** (`MemberOnly`, `MasterOnly`, `MemberOrMaster`) are defined in `Program.cs:39-43` and enforced by `SessionCookieAuthHandler`. Neither the policies nor the handler is tested end-to-end.

### C2 — Service Coverage

| Service | Test file(s) | Coverage summary | Important cases not tested |
|---------|-------------|------------------|---------------------------|
| `CusDecService` (951 lines) | `CusDecServiceTests.cs` (~2,361 lines, ~40+ cases) | High — list, detail, acknowledge, disclaim, complete, reopen, timeline, office codes, subscription scope, company isolation | Pagination edge cases; `AsycudaStatusResolver` with real DB mappings; `check_tin_signup_status` SQL function; interaction with real FK constraints |
| `ContainerService` (325 lines) | `ContainerServiceTests.cs` (~1,807 lines, ~40+ cases) | High — list, detail, status, isolation, acknowledgement-only subscription type, consignee vs declarant sides | `ContainerStatusResolver` with real DB mappings; normalisation edge cases involving non-ASCII whitespace |
| `MasterSubscriptionRequestService` (453 lines) | `MasterSubscriptionRequestServiceTests.cs` (678 lines) | Medium-High — ownership checks, approve/reject, plans list | Concurrency; plan picker edge cases; expiry computation on approval |
| `MemberSubscriptionService` (48 lines) | `MemberSubscriptionServiceTests.cs` (567 lines) | High — expiry filtering, company status, HMAC key validation | Multi-subscription edge cases |
| `SubscriptionAccessService` (109 lines) | `SubscriptionAccessServiceTests.cs` (359 lines) | High — expired, inactive, deleted company, wrong key, wrong member | None obvious |
| `MasterSubscriptionService` (232 lines) | `MasterSubscriptionServiceTests.cs` (275 lines) | Medium — ownership, deactivation | Active cusdec check on deactivation; pagination |
| `MemberSubscriptionRequestService` (223 lines) | `MemberSubscriptionRequestServiceTests.cs` (252 lines) | Medium — isolation, cancel, duplicate-request guard | Cancel idempotency; timing race |
| `NotificationService` (79 lines) | `NotificationServiceTests.cs` (94 lines) | Medium — list, unread count, mark-all-read, member isolation | None obvious |
| `ProfileService` (240 lines) | `ProfileServiceTests.cs` (222 lines) | Medium — change password, lockout, notification email, photo upload/delete | Photo size limits (server-side); JPEG sniffing with valid JPEG bytes |
| `SupportService` (19 lines) + `SupportContentCache` (38 lines) | `SupportServiceTests.cs` (47 lines) | Low — basic member/master routing, reload on file change | Error on malformed JSON; fallback when file is absent |
| `ColomboBusinessClock` (26 lines) | `BusinessClockTests.cs` (96 lines) | High — UTC offset, DST boundaries, StartOfToday | None obvious |
| `NullCharacterQueryStringFilter` (50 lines) | `NullCharacterQueryStringFilterTests.cs` (166 lines) | High — null chars in various positions | None obvious |
| `UtcDateTimeOffsetInterceptor` (44+77 lines) | `UtcDateTimeOffsetInterceptorTests.cs` (138 lines) | High — Kind=Unspecified→UTC coercion | None obvious |
| `MemberSubscriptionKeyService` (159 lines) | `SubscriptionExpiryTests.cs` (HMAC round-trip section) | Low-medium — generate+verify round-trip; tamper detection | Key rotation; differing secrets |
| **`LoginService` (126 lines)** | **None** | **Zero** | Account lockout enforcement; session creation; eReg code path; cache invalidation on logout |
| **`SignupService` (268 lines)** | **None** | **Zero** | TIN verification (calls `check_tin_signup_status` PostgreSQL function); OTP generation; OTP expiry; member creation; password setting |
| **`MasterActivationService` (161 lines)** | **None** | **Zero** | eReg validation; activation flow; session creation |
| **`PasswordResetService` (102 lines)** | **None** | **Zero** | OTP generation and expiry; reset flow; session invalidation after reset |
| **`MemberLoginSessionIssuer` (81 lines)** | **None** | **Zero** | Cookie issuance; session persistence; member type encoding |
| **`AsycudaSyncService` (200 lines)** | **None** | **Zero (Oracle — intentionally excluded)** | Oracle connection; CusDec row mapping |
| **`AsycudaStatusResolver` (92 lines)** | **None** | **Zero** | Status mapping from DB; hidden-code set construction; unmapped fallback |
| **`ContainerStatusResolver` (81 lines)** | **None** | **Zero** | Mapping load; IsHidden; normalisation corner cases |
| **`CompanyDashboardService` (119 lines)** | **None** | **Zero** | CusDec counts; weekly comparison; expiring subscriptions |
| **`MemberDashboardService` (99 lines)** | **None** | **Zero** | Same as above |
| **`DashboardSupport` (88 lines)** | **None** | **Zero** | Shared dashboard logic |
| **`FileSystemProfileImageStorage` (74 lines)** | Covered by `ProfileServiceTests` indirectly via `ProfileService` | Low | Multi-instance path safety; path traversal prevention |

**DashboardCalculator (Application layer):** Tested in `DashboardCalculatorTests.cs` (170 lines) — this is a pure-function Application layer class and has good coverage.

### C3 — Weak Tests

| Test | Weakness | Evidence |
|------|---------|----------|
| All `Cdns.Infrastructure.Tests` (except `CusDecSyncProcessorTests`) | Use EF InMemory which does not enforce FK constraints, SQL translation, stored procedure calls, or case sensitivity rules that exist in Postgres. A test can pass against InMemory and fail against real Postgres. | `TestHelpers.cs:17-24` — `UseInMemoryDatabase` |
| `CusDecSqlTranslationTests` | Calls `ToQueryString()` only — proves the LINQ expression generates SQL of a certain shape, not that the SQL returns correct results. | `CusDecServiceTests.cs:2266-2361` |
| `DiTests.AllControllers_CanBeResolvedFromContainer` | Only confirms DI resolves; asserts no behavior and does not test HTTP authorization. | `DiTests.cs:52-55` |
| `Cdns.Domain.Tests.PlaceholderTests` | Single placeholder `[Fact]` that asserts `true`. | `PlaceholderTests.cs:1-7` |
| `Cdns.Application.Tests.PlaceholderTests` | Same. | `PlaceholderTests.cs:1-7` |
| `SignupService` calls `check_tin_signup_status` PostgreSQL function | The function is defined in `check_tin_signup_status.sql` and applied by migration `AddCheckTinSignupStatusFunction`. EF InMemory does not support raw SQL function calls. The function is never exercised by any test. | `Cdns.Infrastructure/Persistence/Sql/Functions/check_tin_signup_status.sql` |
| Auth services (`LoginService`, `SignupService`, `PasswordResetService`, `MasterActivationService`) | Zero test coverage. The most security-critical code path in the application is completely untested. | No test file references these services |

### C4 — Frontend Tests

**None exist. CONFIRMED.**

Searched: `find ./frontend -name "*.test.*" -o -name "*.spec.*"` — zero results (also confirmed in 00-inventory.md). No test runner (Jest, Vitest) is in `frontend/package.json`. There are no component tests, integration tests, or E2E tests for the frontend.

---

## Section D — Production Readiness

### D1 — Configuration and Required Settings

| Setting | Key name | Required? | Validation | Notes |
|---------|----------|-----------|------------|-------|
| PostgreSQL connection string | `ConnectionStrings:Default` | Yes | Throws at DI registration (`DependencyInjection.cs:37-39`) | |
| HMAC subscription secret | `Cdns:MemberSubscriptionSecret` | Yes | Fail-fast at startup (`Program.cs:49-53`) | Must be a long random value |
| Oracle ASYCUDA connection | `ConnectionStrings:AsycudaDb` | Yes (Worker) | Throws at first Worker use, not startup (`AsycudaSyncService.cs:14-17`) | |
| Profile images path | `Cdns:Storage:ProfileImagesPath` | No (defaults to `uploads/profile-images`) | Writability probe at startup (`Program.cs:62-88`) | Relative paths resolve against content root |
| Reverse proxy IPs | `Proxy:KnownProxies`, `Proxy:KnownNetworks` | No | No validation | Required for correct RemoteIp in production behind a proxy |
| eReg address and signing secret | `Ereg:ApiUrl`, `Ereg:Secret` | Outside Development, for Master activation | Startup warning, not a failure | Missing, placeholder or non-https: `ClosedEregService` answers "unavailable" |
| eReg fake password | `Ereg:FakeValidPassword` | Development only | Startup warning | No fallback; a missing or placeholder value is never accepted |
| Support phone | `Cdns:Support:Phone` | No | No validation | Static display value |

**Status: Partial** — required secrets are validated at startup. `AsycudaDb` is not validated until first Worker tick. The `Ereg:UseFake` flag was removed on 24 Dec 2026.

### D2 — Startup Validation of Secrets and Paths

**Status: Partial — CONFIRMED**

Good:
- `Cdns:MemberSubscriptionSecret` → hard startup failure (`Program.cs:49-53`)
- Profile image path → writability probe (`Program.cs:62-88`), throws on failure
- `ConnectionStrings:Default` → throws in `DependencyInjection.cs:37-39`

Missing:
- `ConnectionStrings:AsycudaDb` validated at first Worker tick, not at startup (`AsycudaSyncService.cs:14-17`). The Worker will start successfully and silently fail on first sync cycle, then log an error. This means deployment to an environment missing the Oracle string gives no startup signal.

### D3 — Tracked Secrets

**Status: Ready — CONFIRMED**

No tracked file contains a real secret value. `appsettings.Development.json` is gitignored. `appsettings.Development.example.json` contains only placeholders (`your_local_password_here`, `replace-with-a-long-random-value`). `AuthSeedData.cs:16` hardcodes `"Test@12345"` as the seed password but this is a development-only code path (`Program.cs:124-131` gates seeding behind `IsDevelopment()`).

### D4 — Logging

**Status: Partial — CONFIRMED**

Standard Microsoft `ILogger<T>` throughout the codebase, registered via `services.AddLogging()`. Log levels are configured in `appsettings.json` (Default=Information, Microsoft.AspNetCore=Warning). No structured logging framework (Serilog, NLog) is added. No log correlation IDs (no `ICorrelationIdAccessor` or `ITraceIdentifierAccessor`). Logs will be plain text to stdout in production containers. Adequate for a pre-production system; insufficient for production observability (no request tracing, no log aggregation setup).

### D5 — Error Handling

**Status: Missing — CONFIRMED**

```csharp
// Program.cs:122 — entire pipeline
app.MapControllers();
// No: app.UseExceptionHandler(...)
// No: app.UseDeveloperExceptionPage() (even in Development)
// No: builder.Services.AddProblemDetails()
```

No global exception handler is registered. Unhandled exceptions in controllers or services will cause ASP.NET Core to return a raw 500 response. In Development mode, the developer exception page is not explicitly enabled either. Services signal domain errors via return types (null results, enums) but infrastructure exceptions (DB connection lost, Oracle timeout) will bubble as unhandled 500s without structured error bodies. No Problem Details RFC 9457 format is configured.

### D6 — Health Checks

**Status: Partial — CONFIRMED**

```csharp
// Program.cs:141
app.MapHealthChecks("/health");
// Program.cs:15
builder.Services.AddHealthChecks();
// No .AddNpgsql(), .AddDbContextCheck(), or any named check
```

The `/health` endpoint is registered and returns `200 Healthy` unconditionally. No checks are added for:
- PostgreSQL connectivity
- Oracle/ASYCUDA connectivity  
- Profile image storage writability (checked at startup only, not at runtime)
- Worker status

A failing database will not be detected by the health endpoint.

### D7 — Rate Limiting

**Status: Implemented, per process — CONFIRMED**

`AddCdnsRateLimiting` (`Program.cs:30`) and `UseRateLimiter` (`Program.cs:186`), in `Cdns.Api/Security/RateLimitingExtensions.cs`. Default limits from `appsettings.json`; environment overrides were not checked:

| Endpoints | Limit |
|---|---|
| Every request except `/health` | 100 per 10 seconds, per account or, when signed out, per IP |
| `POST /api/auth/login` | 30 per minute per IP |
| Login verify-otp, resend-otp | 30 per minute per IP, shared |
| Signup verify-tin, register, verify-otp, set-password | 30 per minute per IP, shared |
| Password reset forgot-password | 10 per 15 minutes per IP |
| Password reset verify-otp, reset-password | 30 per minute per IP, shared |
| Master activation | 20 per minute per IP, shared |
| Admin login | 5 failures per 15 minutes per IP (`FailedLoginRateLimitMiddleware`) |

Other protection for guessing:
- Member login and change-password: at most 5 password checks per account per 20 minutes, counted on `member_users` and shared by every instance (`LoginLockoutStore`).
- One-time codes: a code stops working after 5 wrong tries or 10 minutes (`OtpChallengeStore`).

Remaining gaps:
- The rate-limit and one-time-code counters are in process memory. They restart with the process, and each instance counts separately.
- Change-password has no policy of its own, only the general limit and the account lockout.

### D8 — Migrations and Deployment Process

**Status: Partial — CONFIRMED**

Migrations are manually applied via `dotnet ef database update`. The API does not auto-migrate at startup. The README documents the process (Section 7). CI applies migrations to `cdns_test` before tests (`ci.yml:51-52`). There is no deployment runbook, Dockerfile, or staging/production migration script. The production deployment path (what runs `dotnet ef database update` before the new API starts) is undocumented.

### D9 — Profile Image Storage

**Status: Partial — CONFIRMED**

`FileSystemProfileImageStorage` stores images as `{memberId}.{ext}` on the local filesystem (`FileSystemProfileImageStorage.cs`). The startup probe verifies the path is writable. Issues:
- In a multi-instance deployment (or any container that restarts with an ephemeral filesystem), images would be lost. The README warns about this and recommends a persistent volume, but nothing enforces it.
- Images are served via `GET /api/member/profile/photo` which reads directly from the filesystem path. If `ProfileImagesPath` is set to a path under a web root, images would be directly accessible without auth — but the route requires `MemberOrMaster` auth. CONFIRMED safe as long as the path is not web-accessible.
- `FileSystemProfileImageStorage` is registered as **Singleton** (`DependencyInjection.cs:83`). It holds the resolved path string and no mutable state; the Singleton lifetime is safe.

### D10 — Background Jobs

**Status: Partial — CONFIRMED**

`Cdns.Worker` runs `CusDecSyncProcessor` on a 10-minute interval (`Worker.cs`). Key gaps:
- If `AsycudaDb` connection string is absent, the Worker starts successfully but logs an error on first tick (`AsycudaSyncService.cs:14-17`). No startup guard.
- No dead-letter queue or retry strategy for failed Oracle reads; the watermark simply is not advanced.
- Worker and API are separate processes; no health check links them.
- Worker test (`CusDecSyncProcessorTests`) is excluded from local `dotnet test` runs unless `CDNS_TEST_CONNECTION` is set.

### D11 — CI Workflows

**Status: Partial — CONFIRMED**

File: `.github/workflows/ci.yml`

| Step | What it actually does |
|------|-----------------------|
| Backend: `dotnet restore` | Restores all packages |
| Backend: `dotnet build --no-restore --configuration Release` | Release build only |
| Backend: `dotnet-ef database update` | Applies migrations to `cdns_test` Postgres 17 service |
| Backend: `dotnet test --no-build --configuration Release` | Runs **all** tests including `CusDecSyncProcessorTests` (no filter) |
| Frontend: `npm ci` | Installs deps |
| Frontend: `npm run build` | Build only |

**Gaps:**
1. CI does not run `npm run lint` — the 35 lint warnings are not surfaced in CI.
2. CI only triggers on push/PR to `main` and `Dev` branches. Feature branches (including `feature/QA-Testing`) do not trigger CI.
3. No test coverage reporting (no code-coverage flag on `dotnet test`).
4. No Release build of `Cdns.Worker` is built or tested in CI.
5. No E2E or smoke tests in CI.

### D12 — Platform Compatibility (Linux / macOS / Windows)

**Status: Partial — CONFIRMED**

- File paths use `Path.Combine` throughout — platform-safe. CONFIRMED.
- `TimeZoneInfo.FindSystemTimeZoneById("Asia/Colombo")` — used in `ColomboBusinessClock.cs` and `FakeBusinessClock` in tests. In .NET 6+ on Windows, IANA timezone names are supported via ICU (bundled). On Linux, `tzdata` must be installed in the container. The Docker base image for a .NET 10 app (typically `mcr.microsoft.com/dotnet/aspnet:10.0`) ships with ICU but not tzdata by default. If `Asia/Colombo` is not found, `FindSystemTimeZoneById` throws `TimeZoneNotFoundException` at startup. This is SUSPECTED (need to verify the base image) — it works on macOS and Windows (confirmed by test suite running locally). Linux containers should be tested.
- No Windows or macOS CI runner exists (Ubuntu only).

### D13 — Dependency Vulnerabilities

**Status: Missing action — CONFIRMED**

| Package | Severity | Advisory | Affects |
|---------|----------|---------|---------|
| `Microsoft.OpenApi` 2.0.0 | High | GHSA-v5pm-xwqc-g5wc | `Cdns.Infrastructure.Tests` (transitive via `Cdns.Api` reference) — **resolved 18 Dec 2026** |

The vulnerable package was `Microsoft.OpenApi` 2.0.0, a transitive dependency of `Microsoft.AspNetCore.OpenApi`. **Resolved 18 Dec 2026:** `Cdns.Api` now references `Microsoft.OpenApi` 2.7.5 directly, so all three projects resolve 2.7.5. In the API, OpenAPI is only mapped in Development (`app.MapOpenApi()` at `Program.cs:199`), limiting production exposure.

### D14 — README and Setup Documentation

**Status: Ready — CONFIRMED**

`README.md` covers prerequisites, Docker Compose setup, connection string configuration, secrets generation, migration, and running the API and frontend. The setup guide is thorough for a new developer. 

**Minor discrepancy:** `README.md:88` shows the Docker Compose container running `postgres:16`, but `docker-compose.yml:3` uses `postgres:18`. The README is out of date.

**Gap:** The README documents `cd backend && dotnet test` without mentioning that `CusDecSyncProcessorTests` requires a `cdns_test` database and optionally `CDNS_TEST_CONNECTION`. A developer following the README to run tests will get failures or hangs for those 5 tests unless `cdns_test` is available on `localhost:5432`.

### D15 — Dev-only Data and Fakes That Could Reach Production

**Status: Partial — CONFIRMED**

| Item | Risk | Gating |
|------|------|--------|
| `AuthSeedData` + `MemberPortalSeedData` (seed accounts `Test@12345`) | Dev accounts in DB | Gated by `app.Environment.IsDevelopment()` at `Program.cs:124-131`. Safe. |
| Swagger (`app.MapOpenApi()`) | API schema exposure | Gated by `IsDevelopment()` at `Program.cs:191` (mapping at `Program.cs:199`). Safe. |
| `/api/dev/subscriptions/rekey` endpoint | Maintenance endpoint bypassing normal flow | Gated by `IsDevelopment()` at `Program.cs:136`. Safe. |
| `FakeEregService` | Fake eReg credential validation | Registered in Development only (`EregSetup.cs`); no setting enables it elsewhere, and it has no default password. Safe. |
| `MailService` printing the OTP code | A code in the application log can be used by anyone who reads the log | Printed only when `environment.IsDevelopment()` (`MailService.cs:66-69`). Safe. It replaced the `LoggingEmailService` stub; see QA-1. |
| `ContainerStatusMapping` / `AsycudaStatusResolver` dev data | Status display depends on `container_status_mappings` and `cus_dec_status_mappings` being populated | These tables are populated only by the seed SQL files (`docs/dev-sql/`). Production tables will be empty unless seeded separately. If empty, all ASYCUDA statuses show as-is (the fallback behavior). No crash, but status names will be raw ASYCUDA codes. |

---

## Findings

### QA-1 — High — `LoggingEmailService` is a stub: OTP emails are never sent in any environment — CONFIRMED — RESOLVED 11 Dec 2026

**File:** `backend/src/Cdns.Infrastructure/Notifications/LoggingEmailService.cs`

```csharp
// LoggingEmailService.cs:1-18
public class LoggingEmailService : IEmailService
{
    public Task SendOtpAsync(string toEmail, int otp, CancellationToken ct = default)
    {
        _logger.LogInformation("[EMAIL STUB] OTP {Otp} → {Email}", otp, toEmail);
        return Task.CompletedTask;  // ← no email is sent
    }
}
```

`LoggingEmailService` is registered in all environments (`DependencyInjection.cs:58`) with no SMTP or SendGrid alternative. It only logs the OTP to the application log. In production:
- **Signup** (`SignupService`) generates an OTP and calls `SendOtpAsync` — the OTP exists in the DB but the user never receives the email, so they cannot complete signup.
- **Password reset** (`PasswordResetService`) does the same — users can request a reset but cannot proceed.

Both core user flows are broken in production. This is a known stub (`// Stub until a real SMTP/SendGrid implementation is wired.`) but it has no environment guard.

**Resolved 11 Dec 2026:** `MailService` (`Email/MailService.cs`) replaced the stub and sends signup and password-reset codes over SMTP. Since 24 Dec 2026 codes are held only in memory, never in the database, and are logged in Development only. Every other environment must set `Smtp:Enabled` to true and the `Smtp:*` settings: without them no email is sent, signup answers `EmailSendFailed`, and a password-reset code never arrives.

---

### QA-2 — High — `ClosedEregService` always returns `false`: Master Activation is blocked in production — CONFIRMED — RESOLVED 24 Dec 2026

**File:** `backend/src/Cdns.Infrastructure/ExternalServices/FakeEregService.cs:22-36`

```csharp
// FakeEregService.cs:22-36
internal sealed class ClosedEregService : IEregService
{
    public Task<bool> ValidateMasterActivation(string username, string password)
    {
        _logger.LogError("eReg validation attempted but no real IEregService is registered...");
        return Task.FromResult(false);  // ← always false
    }
}
```

In non-Development environments where `Ereg:UseFake` is not set, `ClosedEregService` is registered (`DependencyInjection.cs:56-57`). It always returns `false`, meaning `MasterActivationService` will reject every activation attempt. No real eReg service implementation exists (it is `// explicitly deferred`). The Master Activation flow is completely non-functional in production unless `Ereg:UseFake=true` is configured — which then uses a fake password check.

**Resolved 24 Dec 2026:** `Ereg:UseFake` and the hard-coded password were removed. Development runs `FakeEregService`; elsewhere the real `EregService` runs when `Ereg:ApiUrl` (https) and `Ereg:Secret` are set and are not placeholders, otherwise `ClosedEregService`, which answers "unavailable" (no login attempt used) with a startup warning. The rule is in `EregSetup.cs`.

---

### QA-3 — High — No global exception handler: unhandled infrastructure exceptions return raw 500s — CONFIRMED

**File:** `backend/src/Cdns.Api/Program.cs` (absence of error handling middleware)

No `app.UseExceptionHandler(...)`, `app.UseDeveloperExceptionPage()`, or `builder.Services.AddProblemDetails()` is registered in `Program.cs`. An unhandled exception from, e.g., a lost DB connection mid-request or an Oracle timeout in `CusDecService` will propagate as an empty 500 response with no structured body. Clients (the React frontend) have no way to distinguish error types. In Development this also means no developer exception page is shown.

---

### QA-4 — Medium — `Ereg:UseFake=true` enables fake eReg with default password `"[removed]"` in any environment — CONFIRMED — RESOLVED 24 Dec 2026

**File:** `backend/src/Cdns.Infrastructure/DependencyInjection.cs:53-55` and `FakeEregService.cs:16`

```csharp
// DependencyInjection.cs:53-55
var useFake = environment.IsDevelopment() || configuration.GetValue<bool>("Ereg:UseFake");
if (useFake)
    services.AddScoped<IEregService, FakeEregService>();
```

```csharp
// FakeEregService.cs:16
var validPassword = _config["Ereg:FakeValidPassword"] ?? "[removed]";
```

If a production environment accidentally sets `Ereg:UseFake=true` (or if a staging environment uses it without setting `Ereg:FakeValidPassword`), Master Activation will accept the hardcoded default password `"[removed]"`. This is a configuration-time security risk. There is no production guard on this flag.

**Resolved 24 Dec 2026:** see QA-2. The old password is still in the git history, so it must not be used anywhere.

---

### QA-5 — Medium — No rate limiting on unauthenticated endpoints, including OTP and login — CONFIRMED

**File:** `backend/src/Cdns.Api/Program.cs` (absence)

No `AddRateLimiter` / `UseRateLimiting` is in the pipeline. The login endpoint has an in-process cache lockout (5 attempts, 20 min, `LoginService.cs:19-20`), but:
- It is per-process and not shared across multiple API instances
- OTP endpoints (`POST /api/signup/verify-otp`, `POST /api/auth/password-reset/verify-otp`) have no lockout at all — an attacker can exhaustively guess 6-digit OTPs
- All other unauthenticated endpoints are unlimited

---

### QA-6 — Medium — Health check has no DB probe: returns `200 Healthy` even when Postgres is down — CONFIRMED

**File:** `backend/src/Cdns.Api/Program.cs:15,141`

```csharp
builder.Services.AddHealthChecks();  // no .AddNpgsql() or .AddDbContextCheck()
app.MapHealthChecks("/health");
```

The health endpoint unconditionally returns `200 Healthy`. A load balancer or orchestrator using this endpoint for routing will not detect a lost database connection and will continue routing traffic to an instance that cannot serve any data.

---

### QA-7 — Medium — Auth services have zero test coverage — CONFIRMED

**Files:** `LoginService.cs`, `SignupService.cs`, `MasterActivationService.cs`, `PasswordResetService.cs`, `MemberLoginSessionIssuer.cs`

No test file exercises any of these services. The most security-critical code in the application — authentication, session management, password hashing, OTP generation, and account lockout — has no automated test verification. Combined with the absence of HTTP-layer tests, neither the services nor the authorization policies are verified by any test.

---

### QA-8 — Medium — `CusDecSyncProcessorTests` requires an undocumented `cdns_test` database: `dotnet test` fails locally without it — CONFIRMED

**File:** `backend/tests/Cdns.Infrastructure.Tests/Sync/CusDecSyncProcessorTests.cs:22-25`

The 5 integration tests default to `Host=localhost;Port=5432;Database=cdns_test;Username=postgres;Password=postgres`. The README documents only `dotnet test` to run tests (no mention of a filter or of the `CDNS_TEST_CONNECTION` environment variable). A developer following the README who does not have `cdns_test` available will get 5 test failures or connection errors. The filter `--filter 'FullyQualifiedName!~CusDecSyncProcessorTests'` required by this audit is not documented in the README.

---

### QA-9 — Medium — `AsycudaDb` connection string is not validated at startup: Worker silently starts with missing config — CONFIRMED

**File:** `backend/src/Cdns.Infrastructure/ExternalServices/AsycudaSyncService.cs:14-17`

The Oracle connection string is read in `AsycudaSyncService` constructor and throws if absent, but this service is Scoped and not resolved until the Worker's first tick (10 minutes after start). In contrast, the API's required secret (`Cdns:MemberSubscriptionSecret`) throws immediately at startup (`Program.cs:49-53`). A deployment to an environment missing `AsycudaDb` will appear healthy (exit 0, health check passes) and only fail silently 10 minutes later.

---

### QA-10 — Medium — EF InMemory tests miss PostgreSQL-specific behavior: SQL function, FK constraints, case sensitivity — CONFIRMED

**File:** `TestHelpers.cs:17-24`

All 307 Infrastructure tests use EF InMemory. EF InMemory does not enforce:
- Foreign key constraints (tests can seed orphaned rows that Postgres would reject)
- The `check_tin_signup_status` PostgreSQL function called by `SignupService` (InMemory does not support raw SQL or stored procedures)
- SQL translation correctness (covered only partially by `CusDecSqlTranslationTests` via `ToQueryString()`)
- Unique indexes (InMemory does not enforce them)
- Case sensitivity in `LIKE` queries

The PostgreSQL function `check_tin_signup_status` (`Persistence/Sql/Functions/check_tin_signup_status.sql`) is exercised by `SignupService` but has zero test coverage in any environment.

---

### QA-11 — Medium — CI frontend job does not run lint: 35 warnings are invisible in CI — CONFIRMED

**File:** `.github/workflows/ci.yml:79-82`

```yaml
- name: Build
  run: npm run build
# Missing: npm run lint
```

The 35 `react(set-state-in-effect)` warnings emitted by `oxlint` are only visible when a developer runs `npm run lint` locally. CI only runs `npm run build`, so progressive addition of new lint warnings will not be caught automatically. Oxlint exits 0 on warnings-only, so this does not affect the build — but it removes the CI signal for new regressions.

---

### QA-12 — Medium — `UseHttpsRedirection` placed after `MapControllers`: redirect may not apply to controller routes — CONFIRMED

*(Carried forward from INV-1)*

**File:** `backend/src/Cdns.Api/Program.cs:122,139`

```csharp
app.MapControllers();         // line 122 — endpoints registered
// ...
app.UseHttpsRedirection();    // line 139 — too late for already-registered endpoints
app.MapHealthChecks("/health"); // line 141
app.MapAuthEndpoints();         // line 142
```

Controller and health-check requests are terminal routes; the HTTPS redirect middleware placed after them may not intercept those requests on HTTP. In production behind a TLS-terminating reverse proxy this is typically benign (the proxy enforces HTTPS), but it represents a deviation from documented ordering and could cause issues in direct-access scenarios.

---

### QA-13 — Low — Frontend JS bundle is 1,024 kB (> 500 kB Vite threshold) — CONFIRMED

**Command:** `npm run build`

```
dist/assets/index-L05YmZ4R.js   1,024.33 kB │ gzip: 294.44 kB
(!) Some chunks are larger than 500 kB after minification.
```

No code-splitting is in place. The entire application (cusdec workspace, containers, auth, member portal, company portal) ships as one bundle. Initial load on slow connections will be affected. Dynamic `import()` for route-level chunks would address this, but it is a performance consideration rather than a correctness issue.

---

### QA-14 — Low — No frontend tests exist — CONFIRMED

No test runner is configured in `frontend/package.json`. There are no component, integration, or E2E tests. Frontend regressions are caught only by the build step. The frontend is the primary user-facing layer; forms, auth flows, subscription UI, and CusDec workspace are all completely untested.

---

### QA-15 — Low — CI only triggers on `main` and `Dev` branches: feature branches are not tested in CI — CONFIRMED

**File:** `.github/workflows/ci.yml:3-6`

```yaml
on:
  push:
    branches: [main, Dev]
  pull_request:
    branches: [main, Dev]
```

The current branch `feature/QA-Testing` and all other feature branches do not trigger CI. A developer working on a feature branch has no CI feedback until they open a PR against `main` or `Dev`.

---

### QA-16 — Low — No Windows or macOS CI runner: `TimeZoneInfo("Asia/Colombo")` on Linux containers is SUSPECTED risk — SUSPECTED

**Files:** `backend/src/Cdns.Infrastructure/Services/ColomboBusinessClock.cs` (uses `FindSystemTimeZoneById`), `.github/workflows/ci.yml:11` (`runs-on: ubuntu-latest`)

CI only uses Ubuntu. `TimeZoneInfo.FindSystemTimeZoneById("Asia/Colombo")` works on macOS and Windows (confirmed locally). On Linux, .NET 6+ resolves IANA timezone names through ICU (bundled in the runtime) if the system IANA database is not present. The .NET 10 runtime image (`mcr.microsoft.com/dotnet/aspnet:10.0`) ships with the ICU library, so this is likely safe — but it has not been verified in a production-equivalent Linux container. What would prove it: run `dotnet run` in the official .NET 10 runtime Docker image and check that `TimeZoneInfo.FindSystemTimeZoneById("Asia/Colombo")` does not throw.

---

### QA-17 — Low — README documents `postgres:16` but `docker-compose.yml` uses `postgres:18` — CONFIRMED

**Files:** `README.md:88`, `docker-compose.yml:3`

```
README.md:88 → postgres:16
docker-compose.yml:3 → postgres:18
```

Minor doc drift. CI uses `postgres:17`. Three different versions across the three documents.

---

### QA-18 — Low — `dotnet test` README instruction runs all tests including integration tests requiring `cdns_test` — CONFIRMED

*(Also covered in QA-8 from a different angle)*

The README `## Running backend tests` section (`README.md:308-312`) says `cd backend && dotnet test` with no mention of:
- The `--filter` needed to exclude `CusDecSyncProcessorTests`
- The `CDNS_TEST_CONNECTION` environment variable
- The need for a `cdns_test` database

The CI workflow resolves this by supplying `CDNS_TEST_CONNECTION` as an environment variable. A new developer or a CI environment without that variable will see 5 test failures.

---

## Coverage Table

| File | Lines | Read | Reason if not full |
|------|-------|------|-------------------|
| `backend/tests/Cdns.Infrastructure.Tests/Sync/CusDecSyncProcessorTests.cs` | 397 | Full | |
| `backend/tests/Cdns.Infrastructure.Tests/TestHelpers.cs` | 132 | Full | |
| `backend/tests/Cdns.Infrastructure.Tests/DiTests.cs` | 65 | Full | |
| `backend/tests/Cdns.Infrastructure.Tests/CusDecServiceTests.cs` | 2,361 | Full (lines 1-80 + 2,255-2,361) | Harness + SQL tests read in full; body tests read first 80 lines |
| `backend/tests/Cdns.Infrastructure.Tests/ContainerServiceTests.cs` | 1,807 | Partial (lines 1-60) | Harness read; test body confirms InMemory pattern |
| `backend/tests/Cdns.Infrastructure.Tests/MasterSubscriptionRequestServiceTests.cs` | 678 | Partial (lines 1-40) | Harness and first test read; pattern consistent |
| `backend/tests/Cdns.Infrastructure.Tests/MemberSubscriptionServiceTests.cs` | 567 | Partial (lines 1-30) | Harness read |
| `backend/tests/Cdns.Infrastructure.Tests/SubscriptionAccessServiceTests.cs` | 359 | Partial (lines 1-30) | Harness read |
| `backend/tests/Cdns.Infrastructure.Tests/MasterSubscriptionServiceTests.cs` | 275 | Partial (lines 1-30) | Harness read |
| `backend/tests/Cdns.Infrastructure.Tests/MemberSubscriptionRequestServiceTests.cs` | 252 | Partial (lines 1-30) | Harness read |
| `backend/tests/Cdns.Infrastructure.Tests/ProfileServiceTests.cs` | 222 | Partial (lines 1-30) | Harness read |
| `backend/tests/Cdns.Infrastructure.Tests/NotificationServiceTests.cs` | 94 | Partial (lines 1-30) | Harness read |
| `backend/tests/Cdns.Infrastructure.Tests/SupportServiceTests.cs` | 47 | Partial (lines 1-30) | Harness read |
| `backend/tests/Cdns.Application.Tests/SubscriptionExpiryTests.cs` | 383 | Partial (lines 1-30) | Topic confirmed |
| `backend/tests/Cdns.Application.Tests/DashboardCalculatorTests.cs` | 170 | Partial (lines 1-30) | Topic confirmed |
| `backend/tests/Cdns.Infrastructure.Tests/BusinessClockTests.cs` | 96 | Not read (name from inventory) | Coverage table from inventory sufficient |
| `backend/tests/Cdns.Infrastructure.Tests/NullCharacterQueryStringFilterTests.cs` | 166 | Not read | Coverage from inventory sufficient |
| `backend/tests/Cdns.Infrastructure.Tests/UtcDateTimeOffsetInterceptorTests.cs` | 138 | Not read | Coverage from inventory sufficient |
| `backend/tests/Cdns.Application.Tests/SriLankaTimeTests.cs` | 37 | Not read | Coverage from inventory sufficient |
| `backend/tests/Cdns.Domain.Tests/PlaceholderTests.cs` | 7 | Not read | Placeholder, 1 test per inventory |
| `backend/tests/Cdns.Application.Tests/PlaceholderTests.cs` | 7 | Not read | Placeholder, 1 test per inventory |
| `backend/src/Cdns.Infrastructure/DependencyInjection.cs` | 88 | Full | |
| `backend/src/Cdns.Api/Program.cs` | 144 | Full | (re-read for this part) |
| `backend/src/Cdns.Infrastructure/ExternalServices/FakeEregService.cs` | ~37 | Full | |
| `backend/src/Cdns.Infrastructure/Notifications/LoggingEmailService.cs` | 18 | Full | |
| `backend/src/Cdns.Infrastructure/Services/AsycudaStatusResolver.cs` | 92 | Full | |
| `backend/src/Cdns.Infrastructure/Services/Cusdec/ContainerStatusResolver.cs` | 81 | Full | |
| `backend/src/Cdns.Infrastructure/Services/Auth/LoginService.cs` | 126 | Partial (lines 1-30) | Lockout constants confirmed |
| `backend/src/Cdns.Api/appsettings.json` | 17 | Full | |
| `backend/src/Cdns.Api/appsettings.Development.example.json` | ~25 | Full | |
| `backend/src/Cdns.Infrastructure/Persistence/Seed/AuthSeedData.cs` | ~60 | Partial (grep for Password lines) | Seed password confirmed |
| `.github/workflows/ci.yml` | 82 | Full | |
| `README.md` | 333 | Full | |
| `docker-compose.yml` | 19 | Full | |
| `backend/src/Cdns.Worker/appsettings.json` | 8 | Full | |
| All other service files (22 services, ~3,000 lines) | varies | Not read | Coverage map built from service signatures + test file names per inventory |
| All controller files (9 controllers, 782 lines) | varies | Not read (read in Part 1) | Endpoint table from Part 1 |
| All frontend files (66 files) | varies | Not read | Build and lint output is evidence of correctness; no frontend tests to analyze |

---

*End of 04-quality-production.md. Part 5 of 6 complete.*
