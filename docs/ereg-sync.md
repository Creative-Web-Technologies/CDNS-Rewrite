# eReg sync (rewrite)

Copies active eReg trade users (MariaDB `customs_web_db.trade_users`) into CDNS as
Company + master Member + MemberUser (login) + CompanyMemberMapping.
Replaces the legacy Windows Service `ERegDataSYncWindowsService` and SP `SyncMasterMemberDetail`.
Rules, bug fixes and decisions: `docs/ereg-sync-spec.md`.

## How one run works

1. **Read** all active eReg users (`status = 1`), 4 columns only (`id, username, company, tin`), keyset paging by `id`.
2. **Stop** if eReg returned 0 rows (eReg down or misconfigured): run marked failed, nothing written.
3. **Clean** each row in C#: email `trim + lowercase`; TIN key = first 9 characters; full TIN kept as `TinRaw`.
   Rows with an empty email are skipped; rows with a TIN shorter than 9 are rejected; 12-digit NIC / unknown TIN shapes are flagged.
4. **Transaction + advisory lock**: if another run holds the lock, this run is skipped.
5. **Write**: one call to the Postgres function `sync_ereg_master_members(jsonb, timestamptz)` with all valid rows.
6. **Commit**, then **record the run** in `task_schedule_app_details` (AppName `EReg`).

What the write does (all insert-or-skip, safe to repeat):

| Table | Rule |
|---|---|
| companies | New eReg id → insert (Active). Existing → update name/TIN only if changed. Status never changed by sync |
| members | New email → insert as CompanyMasterMember. Email of an existing normal member → skipped and counted |
| member_users | New master → login with **no password**, code 0, NotActive, needs eReg verification |
| company_member_mappings | Insert only. Existing links (incl. soft-deleted) never changed |

## Where the code is

| What | File |
|---|---|
| eReg reader (MariaDB / fake) | `src/Cdns.Infrastructure/ExternalServices/MariaDbEregTradeUserSource.cs`, `FakeEregTradeUserSource.cs` |
| Row cleaning + TIN rules | `src/Cdns.Application/Sync/EregRowNormalizer.cs`, `TinRules.cs` |
| Writer (calls the SQL function) | `src/Cdns.Infrastructure/Sync/EregMasterMemberWriter.cs` |
| SQL function (source of truth) | `src/Cdns.Infrastructure/Persistence/Sql/Functions/sync_ereg_master_members.sql` |
| Migration (index, `tin_raw`, nullable password, function) | `src/Cdns.Infrastructure/Migrations/20261204044842_EregSyncSchema.cs` |
| One full run | `src/Cdns.Infrastructure/Sync/EregSyncRunner.cs` |
| Every-N-minutes job | `src/Cdns.Worker/EregSyncWorker.cs` |
| Run-once option | `src/Cdns.Worker/Program.cs` (`--ereg-sync-once`) |
| Tests | `tests/Cdns.Application.Tests/Sync/` (unit), `tests/Cdns.Infrastructure.Tests/Sync/EregSyncRunnerTests.cs` (integration, real Postgres) |

## Settings (`EregSync` section)

| Setting | Default | Meaning |
|---|---|---|
| `Source` | `Fake` | `Fake` = built-in test rows (Development). `MariaDb` = real eReg. Outside Development with no `Source`, nothing is registered (fails closed) |
| `ConnectionString` | — | eReg MariaDB connection. **Never commit it**: environment variable only |
| `Enabled` | `false` | Turns the scheduled job on |
| `IntervalMinutes` | `10` | Minutes between scheduled runs (legacy ≈ 10) |
| `PageSize` | `1000` | Rows per eReg page |

On the server, set them as environment variables (double underscore = section):
`EregSync__Source=MariaDb`, `EregSync__ConnectionString=...`, `EregSync__Enabled=true`.

## How to run

From `backend/`:

| Goal | Command |
|---|---|
| One run now, then exit (exit code 0 = succeeded, 1 = not) | `dotnet run --project src/Cdns.Worker -- --ereg-sync-once` |
| Scheduled (with the ASYCUDA job) | Start `Cdns.Worker` with `EregSync:Enabled = true` |
| Integration tests | `export CDNS_EREG_TEST_CONNECTION="Host=localhost;Port=5432;Database=cdns_ereg_test;Username=postgres;Password=..."` then `dotnet test tests/Cdns.Infrastructure.Tests --filter "FullyQualifiedName~EregSyncRunnerTests"` |

The integration tests **delete and recreate** their database before every test, and refuse to run unless its name ends with `_test`.

Local setup: copy `src/Cdns.Worker/appsettings.Development.example.json` to `appsettings.Development.json` (git-ignored), set the database and password.

## How to check a run

- **Log line** after each run: rows read / valid / skipped / rejected / flagged, and companies / members / logins / links inserted, companies updated, existing normal members skipped, companies no longer in eReg. Logs contain eReg ids only, never emails or TINs.
- **Last run**:
  `SELECT app_name, last_run_date_time, is_success, errors FROM task_schedule_app_details WHERE app_name = 'EReg';`
  `last_run_date_time` is the last attempt (success or failure); check `is_success`.

## Deployment checklist

1. Run a normal database update to the **latest** migration, with no migration name: `dotnet ef database update --project src/Cdns.Infrastructure --startup-project src/Cdns.Api` (from `backend/`). `EregSyncSchema` is included and creates the function.
   **Never name a migration as the target**: `database update EregSyncSchema` would roll back every later migration and drop its columns and tables.
2. Set the environment variables above on the server (never in a committed file).
3. Smoke test against real eReg first: `--ereg-sync-once`, check the log and `task_schedule_app_details`. (Not yet tried against MariaDB 5.5: check the TLS/connector settings.)
4. Then set `EregSync__Enabled=true` and start the Worker.
5. Ask eReg for a read-only account limited to `id, username, company, tin, status` (the table also holds passwords).

## Open items

- Team to confirm: `default_subscription_type = 1` and `first_name = ''` for new masters (copied from legacy).
- Teammates: every other path that saves or searches member emails must use `lower(trim(email))` (spec A8).
- Not built yet: alerting on failed runs; reporting eReg email changes (spec D5).
- Worker: `ValidateOnBuild` is no longer turned off. `WorkerSetup.cs` registers the two services that only the Api provided, so the Worker passes the normal startup check in Development.