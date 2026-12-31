## Protected: database, migrations and seed data

These rules apply to every task, including verification, and override any
instruction to "verify on a fresh database" or "confirm against seeded rows".

1. Never drop, reset, truncate, re-create or re-migrate the cdns_dev database, and
   never run `dotnet ef database drop` or `dotnet ef database update` against it.
   Do not start the API in a way that runs seeding against cdns_dev unless I ask.
2. Never insert, update or delete rows in cdns_dev directly (psql, scripts, EF, or
   any other route). Reading with SELECT is allowed.
3. Never edit, rename, delete or regenerate any existing file under
   backend/src/Cdns.Infrastructure/Migrations/, including the model snapshot.
   Never add a new migration unless I explicitly ask for one in that task.
4. Never edit or delete existing seed data files (AuthSeedData,
   MemberPortalSeedData, or any later seed class) and never change what they
   insert, unless I explicitly ask for a seed change in that task.
5. If a task seems to need any of the above, stop and ask me first. Explain what
   you need and why, and wait for my answer.
6. For verification that needs a database, create a separate throwaway database
   with a different name, point only your own test run at it, and drop only that
   throwaway database afterwards. Tell me its name in your report.
7. Never install Playwright, Puppeteer or any browser automation, and never
   download a browser. Verify UI work with build, lint and API calls only.
8. Never commit, push, or change branches unless I ask.

## Authentication architecture

- Use ASP.NET Core cookie authentication.
- The Admin scheme is named `Admin` and uses the `cdns_admin` cookie.
- The cookie is HTTP-only, `SameSite=Strict`, and always secure outside Development.
- Admin sessions have a 60-minute sliding lifetime and an eight-hour absolute cap enforced by `login_at`.
- Validate employee status, password fingerprint, logout block list, and absolute expiry in `OnValidatePrincipal`.
- Read roles and permissions from the database per request.
- Logout adds the session id to the in-memory block list and calls `SignOutAsync`.
- Persist Data Protection keys with `DataProtection:KeyRingPath`.
- Frontend calls use `credentials: 'include'` and never store or transmit access tokens.

---

## ASYCUDA → Postgres sync: architecture reference

This section was written on 2026-11-26 from reading the code on branch
`feature/asycuda-sync-cusdec` and querying the local databases read-only. The
**Current status** section goes out of date quickly. Re-check it with the
commands at the end of this section before you rely on it.

The legacy system this replaces is the separate repo `cdnsmaster` (on this
machine: `C:\Users\chirath\Desktop\cdnsmaster`). Legacy sync code lives in
`AsycudaDataSyncWindowsService/DataSyncService.cs`, and the legacy SQL Server
procedures live in `Core_Db/StoredProcedures/DataSyncModule/*.sql`.

### Where things live

| Concern | File |
|---|---|
| Cycle orchestration and watermark | `backend/src/Cdns.Worker/Worker.cs` (`RunSyncCycleAsync`) |
| Oracle extraction (all tables) | `backend/src/Cdns.Infrastructure/ExternalServices/AsycudaSyncService.cs` |
| Extraction interface | `backend/src/Cdns.Application/Interfaces/IAsycudaSyncService.cs` |
| DTOs | `backend/src/Cdns.Application/DTOs/Sync/*SyncRow.cs` |
| Processors (C# → Postgres function) | `backend/src/Cdns.Infrastructure/Sync/*SyncProcessor.cs` |
| DI registration | `backend/src/Cdns.Infrastructure/DependencyInjection.cs` |
| Committed function SQL (reference copies) | `backend/src/Cdns.Infrastructure/Persistence/Sql/Functions/*.sql` |
| Functions as actually deployed | inlined in migrations `20261123093850_AddSyncCusDecFunction`, `20261124071911_AddSyncCusDecItemFunction` |
| Scratch / uncommitted function SQL | `backend/sync_cus_dec_updated_v2.sql`, `backend/sync_cus_dec_container.sql`, `backend/sync_cus_dec_container_status.sql` |
| Unique keys | `Persistence/Configurations/Cusdec/*Configuration.cs` + migration `20261113034925_AddUniqueConstraintsToCusdecSyncTables` |
| Tests (run against a real Postgres) | `backend/tests/Cdns.Infrastructure.Tests/Sync/*Tests.cs` |

The `.sql` files under `Persistence/Sql/Functions/` are **not** loaded at runtime
or embedded in the build. Migrations deploy the functions with
`migrationBuilder.Sql(@"...")`. If you change a function, keep the reference
`.sql` file and a new migration in sync by hand.

### The sync cycle

`Worker.ExecuteAsync` runs `RunSyncCycleAsync` and then waits 10 minutes
(`SyncInterval`). Each cycle works like this:

- **One shared watermark for the whole cycle**, not one per table. There is a
  single `task_schedule_app_details` row with
  `AppId = 3f2a9c1e-6b7d-4e3a-9f0a-5d8c4b1e2a77` and
  `AppName = "AsycudaCusDecSync"`. Its `LastRunDateTime` is the start of the
  window for every table. Never change that GUID: changing it resets the
  watermark.
- `runStartTime = DateTimeOffset.UtcNow` is captured at the start, and
  `since = LastRunDateTime?.UtcDateTime ?? runStartTime - 26h`.
- The steps run in order. Today they are `GetChangedCusDecsAsync` →
  `CusDecSyncProcessor`, then `GetChangedCusDecItemsAsync` →
  `CusDecItemSyncProcessor`.
- **There is no shared transaction.** Each processor makes one
  `ExecuteSqlRawAsync("SELECT sync_x(@p_rows, @p_now)")` call, and that call
  commits on its own. If a later step fails, earlier steps stay committed. This
  is safe because every function is an idempotent upsert and the next cycle
  re-reads the same window.
- **The watermark advances only if the whole cycle succeeds.** On success it
  sets `LastRunDateTime = runStartTime`, `IsSuccess = true` and
  `Errors = null`. On any exception it sets `IsSuccess = false` and
  `Errors = ex.ToString()`, and leaves `LastRunDateTime` unchanged. If the cycle
  is cancelled during shutdown, it returns without saving anything.
- Each Oracle method sets its own `endDate = DateTime.Now`, reads **every page
  into memory**, and then calls its processor **once** with the full list. The
  result is one large JSON payload per table per cycle. Legacy called the
  procedure once per page.

### The pattern every table follows

1. **Oracle extraction.** The query is windowed on
   `OP_DATE_TIME BETWEEN :startDate AND :endDate` and paginated with
   `OFFSET :offset ROWS FETCH NEXT :pageSize ROWS ONLY`. It loops until a page
   comes back short. If a row fails to map, it is logged and skipped; it does
   not fail the cycle.
2. **DTO.** A plain class in `Cdns.Application/DTOs/Sync`.
3. **Processor.** It returns early when `rows.Count == 0`. Otherwise it
   serializes the rows with `System.Text.Json` (default PascalCase property
   names) and passes `p_rows` as `jsonb` and `p_now` (`DateTime.UtcNow`) to the
   function. `sync_cus_dec` takes `p_now` as `timestamp without time zone`; the
   other functions take `timestamptz`.
   **The SQL reads fields as `elem->>'PascalName'`. If you rename a DTO
   property, that column silently becomes NULL.**
4. **Postgres function.** Every function has the same structure:
   ```sql
   WITH source AS (SELECT ..., ord FROM jsonb_array_elements(p_rows) WITH ORDINALITY AS t(elem, ord)),
   deduped  AS (SELECT DISTINCT ON (<business key>) * FROM source ORDER BY <business key>, ord DESC),
   resolved AS (SELECT d.*, parent.id ... FROM deduped d LEFT JOIN <parent> ...)
   INSERT INTO <table> (...) SELECT ... FROM resolved
   ON CONFLICT (<business key>) DO UPDATE SET <narrow, legacy-matching column list>,
       <parent_fk> = COALESCE(<table>.<parent_fk>, EXCLUDED.<parent_fk>),
       last_sync_date = EXCLUDED.last_sync_date;
   -- then: reconciliation UPDATE for this table's children (see below)
   ```
   - The dedup is required. If a batch contains the same key twice, Postgres
     fails with `ON CONFLICT DO UPDATE command cannot affect row a second time`.
   - `ord DESC` keeps the **last** occurrence in the batch.
     **Exception:** `sync_cus_dec_item` uses `ord ASC`, which keeps the
     **first** occurrence. No commit message or comment explains why. Treat it
     as unexplained, not as a deliberate rule.
   - The `COALESCE(existing, EXCLUDED)` on the parent foreign key means an
     upsert never un-links a child that was already linked.

### Linking children to parents (two layers)

A child row can arrive before its parent, so each link is resolved in two
places:

1. **Inline:** the child's own function does a `LEFT JOIN` to the parent at
   insert/update time. If the parent isn't there yet, the foreign key is NULL.
2. **Reconciliation:** the **parent's** function, after its own upsert, runs a
   table-wide `UPDATE` that fills in children whose foreign key is still NULL.

The reconciliation block goes in the **parent's** function, not the child's.
Commit `f24f409` explains why: when it lived in the child's function, an
orphaned child was never re-linked once the parent arrived. When you add a new
child table, add its reconciliation block to the parent's function.

| Child column | Inline join (in the child's function) | Reconciled from | Match on |
|---|---|---|---|
| `cus_dec_items.cus_dec_id` (+ `cus_dec_global_identity`) | `sync_cus_dec_item`: `LEFT JOIN cus_decs` | `sync_cus_dec` (committed + migrated) | `cus_dec_external_system_number` |
| `cus_dec_containers.cus_dec_id` (+ `cus_dec_global_identity`) | `sync_cus_dec_container`: `LEFT JOIN cus_decs` | `sync_cus_dec`, **scratch v2 only** (`backend/sync_cus_dec_updated_v2.sql`) | `cus_dec_external_system_number` |
| `cus_dec_container_statuses.cus_dec_container_id` | `sync_cus_dec_container_status`: `LEFT JOIN cus_dec_containers` | `sync_cus_dec_container` (scratch only) | `(cus_dec_external_system_number, container_number = cus_dec_containers.container)` |

Container reconciliation in `sync_cus_dec` (scratch v2):
```sql
UPDATE cus_dec_containers cdc
SET cus_dec_id = cd.cus_dec_id,
    cus_dec_global_identity = cd.global_identity
FROM cus_decs cd
WHERE cdc.cus_dec_id IS NULL
  AND cdc.cus_dec_external_system_number = cd.cus_dec_external_system_number;
```
Container-status reconciliation in `sync_cus_dec_container` (scratch):
```sql
UPDATE cus_dec_container_statuses ccs
SET cus_dec_container_id = cdc.cus_dec_container_id
FROM cus_dec_containers cdc
WHERE ccs.cus_dec_container_id IS NULL
  AND ccs.cus_dec_external_system_number = cdc.cus_dec_external_system_number
  AND ccs.container_number = cdc.container;
```
Things to know about reconciliation:
- It runs only when the parent's processor is called with **at least one
  row**, because of the processor's `rows.Count == 0` early return. When it does
  run, it covers the whole table, so any later non-empty parent batch fixes
  older orphans.
- `(cus_dec_external_system_number, container)` is **not unique** in
  `cus_dec_containers`; the unique key is `(…, container_key)`. See open issue 2.

### Per-table reference

#### CusDec → `cus_decs`
- **Oracle** (`GetChangedCusDecsAsync`, page size 3000): reads
  `awunadm.sad_general_Segment g`, filtered with
  `EXISTS (UN_ASYBRK_TRACK k JOIN UN_ASYBRK_IED e … e.BINDER_ID = 'B_asysad' AND k.OP_DATE_TIME in window)`,
  sorted `ORDER BY g.INSTANCEID`. That sort is stable as long as INSTANCEID is
  unique per row in that table.
- **Mapping quirks kept from legacy:**
  - For `IM` (import), consignee/supplier names come from the Consignee/Exporter
    columns. For `EX` (export), they are swapped.
  - If `ConsigneeTinNumber` is empty, it falls back to `Exporter_TIN`.
  - `CusDecDate` is set from `Reg_Date`.
  - `DeclarantCompanyName`, `BlNumber`, `NoOfItems` and `Exporter` are always
    NULL, because legacy never populated them (see the comment in
    `AsycudaSyncService.MapRow`).
- **Function** `sync_cus_dec(jsonb, timestamp)`:
  - Key: `cus_dec_external_system_number`.
  - Company lookup:
    `companies.tin_number = LEFT(tin, 9) ORDER BY company_id LIMIT 1`, done with
    `LEFT JOIN LATERAL`.
  - On conflict it updates only `release_date`, `declarant_company_id`,
    `consignee_company_id`, `declarant_company_name`,
    `consignee_company_name`, `supplier_company_name` and
    `last_sync_date_time`. This matches the legacy `SyncCusDec.sql`
    `WHEN MATCHED` clause.
  - It then reconciles items (committed) and, in scratch v2, containers.
- **Tests:** 5 in `CusDecSyncProcessorTests`:
  - two Worker watermark tests (advances on success; does not advance on failure)
  - insert
  - update touches only the legacy field set
  - TIN-to-company lookup using a 12-character TIN truncated to 9

  No test sends duplicate keys within one batch.

#### CusDecItem → `cus_dec_items`
- **Oracle** (`GetChangedCusDecItemsAsync`, page size 500): reads `SAD_ITEM`,
  inner-joined to `SAD_GENERAL_SEGMENT` and inner-joined to
  `SAD_SUPPLEMENTARY_UNIT` on `(INSTANCEID, KEY_ITM_NBR)`. It uses the same
  `B_asysad` EXISTS window. It sorts `ORDER BY sgs.INSTANCEID` **only**.
  - That sort is not unique per row, so pagination is unstable: rows can be
    skipped or duplicated at page boundaries. This is the same as legacy and
    has **not** been fixed yet.
  - Because of the INNER JOIN, items with no supplementary-unit row are
    dropped. This is also the same as legacy.
- **Function** `sync_cus_dec_item(jsonb, timestamptz)`:
  - Key: `(cus_dec_external_system_number, cus_dec_item_number)`. Dedup uses
    `ord ASC`.
  - On conflict it updates `unit_price`, `bl_number`, the COALESCE'd foreign
    keys, and `last_sync_date`. Legacy's `WHEN MATCHED` set only `UnitPrice`
    and `BlNumber`.
- **Tests:** 4 in `CusDecItemSyncProcessorTests`:
  - insert as an orphan
  - update touches only `unit_price` and `bl_number`
  - inline parent resolution
  - an orphan is reconciled by a later `sync_cus_dec`

#### CusDecContainer → `cus_dec_containers`
- **Oracle** (`GetChangedCusDecContainersAsync`, page size 1000): reads
  `SAD_CONTAINERS sc`, inner-joined to `SAD_GENERAL_SEGMENT`, left-joined to
  `CONTAINER_PASS cp ON cp.SAD_INS = sgs.INSTANCEID AND cp.CTN_NBR = sc.IDT`,
  using the same `B_asysad` EXISTS window. A container can have several
  container-pass rows, so they are ranked:
  ```sql
  ROW_NUMBER() OVER (PARTITION BY sc.INSTANCEID, sc.KEY_RNK
                     ORDER BY cp.CPN_DAT DESC NULLS LAST, cp.CPN_NBR DESC NULLS LAST) AS Pass_Rank
  ... WHERE Pass_Rank = 1 ORDER BY Instance_Id, Container_Key
  ```
  This keeps exactly one row (the latest pass) per `(INSTANCEID, KEY_RNK)`, and
  the final sort is unique, so pagination is stable.
- **Mapping:**

  | Target | Oracle source |
  |---|---|
  | `ContainerKey` | `KEY_RNK` |
  | `Container` | `sc.IDT` |
  | `Type` | `sc.TYP` |
  | `Vessel` | `cp.VESSEL` |
  | `ArrivalDate` | `cp.SEA_ARR` |
  | `Location` | `cp.CHN_COD` |
  | `CurrentStatus` | **`cp.DESTINATION`** (legacy-identical; see the design rule) |
  | `ContainerPassNumber` | `cp.CPN_NBR`, or 0 if NULL |

  The DTO has no `Size` or `Voyage` fields, and the function never reads or
  writes those columns.
- **Function** `sync_cus_dec_container(jsonb, timestamptz)` (scratch):
  - Key: `(cus_dec_external_system_number, container_key)`.
  - On conflict it updates `location`, `current_status`, `arrival_date`,
    `vessel`, `container_pass_number`, the COALESCE'd foreign keys and
    `last_sync_date`.
  - `container`, `type` and `global_identity` are set on insert only.
  - It then reconciles container statuses.
- **Tests:** 5 in `CusDecContainerSyncProcessorTests`:
  - insert (`size` and `voyage` stay NULL)
  - update touches only the narrow field set (`container` and `type` are not
    overwritten)
  - inline `cus_dec_id` resolution
  - an orphan container is reconciled by `sync_cus_dec`
  - an orphan status is reconciled by `sync_cus_dec_container`

#### CusDecContainerStatus → `cus_dec_container_statuses`
- **Two independent Oracle flows** write into this one table. Both run through
  `RunContainerStatusQueryAsync` (page size 3000), one after the other on the
  same connection. Their results are concatenated, **container-pass rows first
  and dispatch rows second**.
  - **Container-pass flow:** reads `UN_ASYCTN_TRACK uat`, joined to
    `UN_ASYCTN_IED uai` (`BINDER_ID = 'B_ContainerPass'`), then
    `CONTAINER_PASS cp ON cp.INSTANCE_ID = uai.INSTANCE_ID`, then
    `SAD_GENERAL_SEGMENT ON sgs.INSTANCEID = cp.SAD_INS`. The container number
    is `cp.CTN_NBR`.
  - **Dispatch flow:** reads `UN_ASYCDN_TRACK`, joined to `UN_ASYCDN_IED`
    (`BINDER_ID = 'B_CDN'`), then `CARGO_DISPATCH_TAB cadt`, then
    `CUSDEC_DISPATCH_TAB cdt`. It joins to `SAD_GENERAL_SEGMENT` on
    `(SAD_COD, SAD_YEA, SAD_SER, SAD_NBR)` =
    `(IDE_CUO_COD, DEC_REF_YER, IDE_REG_SER, IDE_REG_NBR)`. The container
    number is `cadt.CTN_NBR`.
  - Both flows window on `uat.OP_DATE_TIME`, **not** on the `B_asysad` track
    that the other tables use.
  - Both flows sort `ORDER BY INSTANCEID, IED_ID, DOC_VER`, which is better than
    legacy's `ORDER BY INSTANCEID`. However, one dispatch event (one
    IED_ID/DOC_VER) can cover several containers, so that sort is still not
    unique in the dispatch flow. See open issue 7.
- **Mapping:**

  | Target | Oracle source |
  |---|---|
  | `Status` | `STATUS` |
  | `Description` | `OP_NAME` |
  | `StatusDateTime` | `CLOSED_DATE_TIME` |
  | `ExternalSystemNumber` | `IED_ID` |
  | `ContainerStatusNumber` | `DOC_VER` |

- **Function** `sync_cus_dec_container_status(jsonb, timestamptz)` (scratch):
  - Key: **`(external_system_number, container_status_number, container_number)`**.
  - Inline join:
    ```sql
    LEFT JOIN cus_dec_containers cdc
        ON cdc.cus_dec_external_system_number = d.cus_dec_external_system_number
       AND cdc.container = d.container_number
    ```
  - On conflict it updates `status`, `description`, `status_date_time`,
    `cus_dec_external_system_number`, the COALESCE'd `cus_dec_container_id`,
    and `last_sync_date`. Updating `cus_dec_external_system_number` on
    conflict is a small deviation: legacy's `WHEN MATCHED` set only
    Status/Description/StatusDateTime/LastSyncDate.
  - Within one batch, dispatch rows come after container-pass rows, so
    `ord DESC` means **a dispatch row wins** a same-key collision in the batch.
- **Unique index (important):**
  - The committed `CusDecContainerStatusConfiguration` has
    `HasIndex(x => new { x.ExternalSystemNumber, x.ContainerStatusNumber }).IsUnique()`.
    Migration `20261113034925` creates it as
    `ix_cus_dec_container_statuses_external_system_number_container` on
    **2 columns**, and that 2-column index is what exists in `cdns_dev`.
  - The scratch function's 3-column `ON CONFLICT` needs a matching 3-column
    unique index, and the old 2-column index must be dropped. Otherwise rows
    that share an event but have different containers violate the old index.
  - That 3-column index exists **only** in `cdns_container_verify`, as
    `ix_cus_dec_container_statuses_ext_sys_num_status_num_container`. It was
    created by hand; no migration or EF configuration creates it.
  - If you apply the scratch function to `cdns_dev` as it stands, it fails at
    runtime with `42P10: there is no unique or exclusion constraint matching
    the ON CONFLICT specification`.
  - To make this real you need three changes: update the EF configuration,
    add a new migration that drops the 2-column index and creates the 3-column
    one, and regenerate the snapshot. **Ask the user first (rule 3).**
  - `container_number` is nullable, and unique indexes treat NULLs as distinct
    by default. A status row with a NULL container number would therefore never
    match on conflict, and would be inserted again every cycle. Consider
    `NULLS NOT DISTINCT` (Postgres 15+; dev is 18, CI is 17). Whether Oracle
    ever returns a NULL `CTN_NBR` here has not been checked.
- **Tests:** 4 in `CusDecContainerStatusSyncProcessorTests`:
  - insert as an orphan
  - update of status fields
  - inline container resolution
  - `KeepsDistinctRows_WhenSameEventCoversDifferentContainers`. This is the
    data-loss regression test, and it **only passes on a database that has the
    3-column index.**

### Governing design rule for this rewrite

**Business behaviour and field mappings stay identical to legacy, even where
they look odd. Only genuine technical bugs get fixed.** Do not "correct" a
mapping without the user's explicit agreement.

Legacy oddities that are kept on purpose:
- `CusDecContainer.CurrentStatus` comes from Oracle `CONTAINER_PASS.DESTINATION`.
- `DeclarantCompanyName`, `BlNumber`, `NoOfItems` and `Exporter` on CusDec are
  never populated.
- The IM/EX consignee/supplier swap.
- The `LEFT(tin, 9)` company match.
- Narrow `ON CONFLICT` update sets.
- Items without a supplementary-unit row are dropped.
- Container-status rows from two flows share one table with no discriminator.

Legacy technical bugs that were found (paths are in `cdnsmaster`) and how each
was handled:

| # | Legacy bug | Where (legacy) | Rewrite handling |
|---|---|---|---|
| 1 | The watermark advanced even when the run had errors: `UpdateLastSyncDateTime()` is called in both the error and success branches. | `DataSyncService.cs` `Start()`, lines 43-51 | **Fixed** in `Worker.RunSyncCycleAsync`. |
| 2 | Duplicate-row selection was non-deterministic: `ROW_NUMBER() OVER (PARTITION BY … ORDER BY (SELECT NULL))`. | `SyncCusDecItem.sql`, `SyncCusDecContainer.sql`, `SyncCusDecContainerStatus.sql` | **Fixed:** `DISTINCT ON … ORDER BY ord`, which is deterministic within a batch. For containers, the real choice is made in Oracle by ranking on `CPN_DAT DESC, CPN_NBR DESC`. |
| 3 | `SyncCusDec` didn't dedup its batch, so a duplicate external number in one batch made the MERGE fail. | `SyncCusDec.sql` | **Fixed** (commit `41d71cb`). |
| 4 | Reconciliation timing was fragile. Child foreign keys were fixed inside the child's own procedure (`SyncCusDecContainer.sql` lines 111-115, `SyncCusDecContainerStatus.sql` lines 85-89) and in an end-of-run `DataSyncPostRun`. The container `CusDecGlobalIdentity` backfill only touched rows where `LastSyncDate` was today (`SyncCusDecContainer.sql` lines 105-109). | see left | **Fixed:** inline `LEFT JOIN` plus reconciliation in the parent's function (items: committed; containers and statuses: scratch). There is no `DataSyncPostRun` equivalent. |
| 5 | Pagination was unstable: `ORDER BY INSTANCEID` over rows that aren't unique per INSTANCEID. | every legacy Oracle query | **Fixed** for containers (ranked, unique sort). **Partly** fixed for statuses (see open issue 7). **Not fixed** for items. |
| 6 | Data loss from an under-specified unique key. The container-status key `(ExternalSystemNumber, ContainerStatusNumber)` kept only one container, chosen arbitrarily, when one dispatch event covered several containers. | `SyncCusDecContainerStatus.sql` | **Fixed in scratch only** (3-column key). Needs a migration; see above. |
| 7 | Every container update overwrote `Voyage` with NULL; nothing ever populated it. | `SyncCusDecContainer.sql` line 51 | **Fixed:** `size` and `voyage` are never touched. |

### Known limitation, deliberately not fixed

- **Cross-flow ID collision in `cus_dec_container_statuses`.** `IED_ID` and
  `DOC_VER` come from two different Oracle track tables (`UN_ASYCTN_*` for
  container-pass, `UN_ASYCDN_*` for dispatch). If the numeric ranges ever
  overlap, a row from one flow can overwrite an unrelated row from the other.
  No discriminator column exists, the same as legacy. This is documented in
  `CusDecContainerStatusSyncRow.cs` and `sync_cus_dec_container_status.sql`.
  Revisit only if it is actually observed.

### Open issues found on 2026-11-26 (not decided; ask before changing)

1. **Legacy `GetDispatchContainers()` was not ported.**
   - Legacy writes a second set of rows into `CusDecContainer` from
     `CUSDEC_DISPATCH_TAB` + `CARGO_DISPATCH_TAB` (`DataSyncService.cs` lines
     839-972, calling the same `SyncCusDecContainer` procedure).
   - Its mapping: `ContainerKey = cadt.INSTANCE_ID`,
     `CurrentStatus = cadt.PRT_ULD`, `Location = LRY_CLN`, `Vessel = EXVESSEL`,
     `ArrivalDate = CDN_DAT`, `ContainerPassNumber = CDN_NBR`.
   - The rewrite only ports the SAD_CONTAINERS/CONTAINER_PASS source. Under the
     design rule above, this is a gap unless it is intentionally dropped.
     Nothing in the repo says it was.
2. **A multi-match in the container-status inline join would stall the whole
   sync.**
   - The join `cus_dec_containers ON (ext, container)` is not on a unique key.
   - If two container rows share `(ext, container)`, one status row turns into
     two rows with the same conflict key. Postgres then raises
     `21000: ON CONFLICT DO UPDATE command cannot affect row a second time`.
   - That error fails the whole call, so the cycle fails and the watermark
     never advances; every later cycle retries the same window and fails again.
   - This becomes very likely if issue 1 is ported, because the same container
     number would then exist under two different `container_key` values.
   - A safer option: `LEFT JOIN LATERAL (… ORDER BY cus_dec_container_id LIMIT 1)`,
     the same approach as the company lookup.
   - The reconciliation `UPDATE … FROM` does not error on a multi-match; it
     just picks an arbitrary row.
3. **The watermark lookback differs from legacy, and the Worker comment
   describes it wrongly.**
   - Legacy's `GetLastSyncDate()` returns `lastRunDateTime.AddHours(-26)` on
     **every** run (`DataSyncService.cs` line 207), so each legacy run re-reads
     26 hours of overlap.
   - The rewrite uses the 26-hour lookback only when there is no previous run.
   - The Worker comment says this "matches legacy's own fallback window", which
     is not accurate.
   - The narrower window can miss Oracle rows that are committed late or have
     backdated `OP_DATE_TIME` values.
4. **Timezones are mixed in the Oracle window.**
   - `since` is formatted from a **UTC** wall clock (`LastRunDateTime.UtcDateTime`).
   - `endDate` is the **local** `DateTime.Now`.
   - Legacy used local time for both.
   - On a +05:30 host this widens the window start by 5.5 hours (extra overlap,
     no gap).
   - The timezone of Oracle's `OP_DATE_TIME` has not been verified.
5. **Timestamps without an offset are cast with `::timestamptz`.**
   - This applies to `arrival_date` and `status_date_time`.
   - Oracle `DateTime` values have `Kind = Unspecified`, so they are serialized
     without an offset, and Postgres reads them in the session `TimeZone`.
   - The local server uses `Asia/Colombo`. A UTC-configured server would shift
     these values by 5.5 hours.
6. **Reconciliation is skipped for a table when its parent's batch is empty**,
   because of the processor's `rows.Count == 0` early return.
7. **Dispatch-flow status pagination needs `CTN_NBR` as a tie-breaker.**
   `(INSTANCEID, IED_ID, DOC_VER)` is not unique when one event covers several
   containers.
8. **CusDecItem pagination is still unstable** (see legacy bug 5), and its dedup
   uses `ord ASC` with no recorded reason.
9. **The local `cdns_test` database is stale.**
   - It only has migrations up to `20261117061425` and none of the sync
     functions, so the sync tests fail against it on the default connection.
   - CI (`.github/workflows/ci.yml`) runs `dotnet ef database update` on a fresh
     `cdns_test` using **committed migrations only**. The container and status
     tests will therefore fail in CI until a migration adds those functions and
     the 3-column index.
10. **The scratch SQL was applied to `cdns_container_verify` with a non-UTF-8
    client encoding.** Em-dashes in the comments are stored as `â€”`; the
    logic is unaffected. Apply future SQL as UTF-8; migrations already do this.

### Current status (as of 2026-12-31)

Updated on 2026-12-31, when `origin/Dev` (`1a6a5e0`) was merged into this branch.
The per-table reference above (written 2026-11-26) predates much of this; where
they disagree, this section and the code win.

#### Migrations: one ASYCUDA migration, after all of Dev's

- `20261231120057_AddAsycudaSync` is the only ASYCUDA migration. It adds the
  container `source` column and its check constraint, the two changed unique
  indexes, `cus_dec_inspections.value` NOT NULL, and all 10 sync functions.
- It replaces this branch's nine earlier migrations (`20261207040703` to
  `20261216092505`), which were never on Dev. Two of Dev's own migrations,
  `20261124163823` and `20261125054339`, had been deleted here and are restored.
- **A database that has any of the nine old migrations cannot be upgraded**: EF
  would run Dev's two restored migrations again and fail. It must be recreated
  (for cdns_dev, ask first: rule 1).
- `Down` fails and rolls back, deleting nothing, if the sync has stored rows that
  the older two-column unique indexes do not allow.

#### Main sync worker (`Cdns.Worker/Worker.cs`): all 11 extraction steps wired

One shared window per cycle (`SyncWindow`: watermark minus `Sync:Overlap`, or
`Sync:FirstRunLookback` ago on the first run, up to the cycle start; bound to
Oracle as Colombo local text). The steps live in
`Cdns.Infrastructure/Sync/SyncCycleRunner.cs`
(`Task<SyncCycleResult> RunAsync(SyncWindow, CancellationToken)`, scoped, registered
in `AddInfrastructure`) and run in this order, each followed by its processor.
The runner owns no watermark; the Worker computes the window, owns the
app-detail row and error handling, and builds `Errors` from
`SyncCycleResult.SkippedSummaries`. Step names are in `SyncStepNames`. A row that
fails to map is skipped and recorded, and any skipped row keeps the watermark
from advancing.

| # | Step | Extraction (`AsycudaSyncService*.cs`) | Function | Created by migration |
|---|---|---|---|---|
| 1 | CusDec | `GetChangedCusDecsAsync` | `sync_cus_dec` | `20261231120057_AddAsycudaSync` |
| 2 | CusDecItem | `GetChangedCusDecItemsAsync` | `sync_cus_dec_item` | `20261231120057_AddAsycudaSync` |
| 3 | Container (main) | `GetChangedCusDecContainersAsync` | `sync_cus_dec_container` | `20261231120057_AddAsycudaSync` |
| 4 | Container (dispatch) | `GetChangedDispatchCusDecContainersAsync` | same as 3 | same as 3 |
| 5 | ContainerStatus | `GetChangedCusDecContainerStatusesAsync` | `sync_cus_dec_container_status` | `20261231120057_AddAsycudaSync` |
| 6 | Status history | `GetChangedCusDecStatusesAsync` | `sync_cus_dec_status` | `20261231120057_AddAsycudaSync` |
| 7 | Exit notes | `GetChangedCusDecExitNotesAsync` | `sync_cus_dec_status` (same processor as 6) | same as 6 |
| 8 | InspectStatus | `GetChangedCusDecInspectStatusesAsync` | `sync_cus_dec_inspect_status` (own table) | same as 6 |
| 9 | Tax | `GetChangedCusDecTaxesAsync` | `sync_cus_dec_tax` | `20261231120057_AddAsycudaSync` |
| 10 | Inspection | `GetChangedCusDecInspectionsAsync` | `sync_cus_dec_inspection` | `20261231120057_AddAsycudaSync` |
| 11 | InspectionSectionTab | `GetChangedCusDecInspectionSectionTabsAsync` | `sync_cus_dec_inspection_section_tab` | `20261231120057_AddAsycudaSync` |

- Steps 4 and 6-11 share one paging loop (`ReadAllPagesAsync` in
  `AsycudaSyncService.cs`); steps 1, 2, 3 and 5 have their own loops.
- Every query's ORDER BY is meant to be unique, with two exceptions:
  - The container-status dispatch flow is not unique (open issue 7).
  - Step 4's order is unique only if `(INSTANCEID, cadt.INSTANCE_ID, CTN_NBR)`
    is unique after its GROUP BY. This is unverified.
- Order differs from legacy (`WS:20-53`). Dispatch containers run straight after
  main containers instead of near the end, and exit notes run before inspect
  status.
- Every Oracle DATE is converted with `SriLankaTime.FromColomboToUtc`.

#### PaymentSummary worker (`Cdns.Worker/PaymentSummaryWorker.cs`)

- Separate hosted service with its own `task_schedule_app_details` row
  (`AppName = "AsycudaPaymentSummarySync"`,
  `AppId = e0234fe0-1d16-435d-a8db-46114357d760`; never change it).
- The first cycle runs 10 minutes after start, then hourly.
- Each cycle is a full-history recompute with no window. It is one Oracle query
  (`ReadPaymentSummaryBatchesAsync`) that merges legacy's three aggregates with
  UNION ALL and orders by `NLSSORT(UPPER(RTRIM(..)),'NLS_SORT=BINARY')`.
- The result is streamed in batches of about 5000 rows. `PaymentSummaryBatcher`
  never splits a normalised TIN pair across batches, because
  `sync_cus_dec_payment_summary` (migration `20261231120057_AddAsycudaSync`) sums the
  variants of a pair only within one call and then overwrites the stored totals.
- A mapping error fails the whole read. On failure, `LastRunDateTime` stays
  unchanged, and batches already written keep their new totals.

#### Both workers

- **Off by default.** `Sync:Enabled` must be `true` for `Worker` and
  `PaymentSummaryWorker` to do anything; otherwise each logs one line and stops.
  It does not affect eReg, auto-complete, `--smoke` or `--backfill`.
- Both are registered in `WorkerSetup.AddCdnsWorker()`. The one-shot modes use
  `WorkerSetup.AddOneShotMode()`.
- Timing comes from `Sync` in `Cdns.Worker/appsettings.json`, bound to
  `SyncOptions` and validated at startup: `Interval`, `Overlap`,
  `FirstRunLookback`, `PaymentSummaryInterval`, `PaymentSummaryInitialDelay`,
  `OracleCommandTimeoutSeconds` (default 600, must be > 0).
- `Sync:OracleCommandTimeoutSeconds` (read by `AsycudaSyncService` from `IConfiguration`, so
  service, `--smoke` and `--backfill` all use it) is the `CommandTimeout` of every windowed
  extraction command, per page. A timeout throws `AsycudaStepTimeoutException` ("<Step> page N
  timed out after Ns"): it is not a skipped row, fails the cycle, and leaves the watermark alone.
  PaymentSummary keeps its own 900 s.
- An outer try/catch around each cycle logs and swallows failures outside the
  cycle's own try (resolving services, loading or saving the app-detail row), so
  the loop keeps running.
- Oracle is read from `ConnectionStrings:AsycudaDb`, in `AsycudaSyncService`'s
  constructor. It is in no appsettings file: supply it through user secrets or
  the `ConnectionStrings__AsycudaDb` environment variable.

#### One-shot modes: `--smoke` and `--backfill` (`Cdns.Worker/Modes/`)

`Program.cs` parses the arguments (`WorkerCommandLine`). With neither flag it runs
the hosted services exactly as before. With either flag it builds a host for
configuration and logging only (log level Warning), registers **no** hosted
services, never starts the host, and exits. Any unknown argument in these modes
is an error (exit code 2, usage printed); host arguments such as
`--environment` are not accepted there, so set `DOTNET_ENVIRONMENT` instead.
`dotnet run` uses the launch profile, which sets `DOTNET_ENVIRONMENT=Development`,
so user secrets and `appsettings.Development.json` are loaded, and that file's
`ConnectionStrings:Default` points at **cdns_dev**.

```bash
cd backend/src/Cdns.Worker
# Smoke: read-only, last N hours (default 2; decimals allowed)
dotnet run -- --smoke --hours 2
# Backfill: dry run first (prints target DB and plan, writes nothing, exit 2)
dotnet run -- --backfill --from 2026-01-01 --to 2026-02-01 --chunk-hours 24
# Backfill: actually write
dotnet run -- --backfill --from 2026-01-01 --to 2026-02-01 --chunk-hours 24 --yes
```

- **Smoke** (`SmokeRunner`) needs **only** `ConnectionStrings:AsycudaDb`. It does
  not call `AddInfrastructure`, so no DbContext exists and Postgres is never
  touched. It runs the 11 `GetChanged*` methods for `[now - hours, now]`, then
  `ReadPaymentSummaryBatchesAsync(500)` and stops after 2 batches. One line per
  step: name, rows, skipped (up to 5 keys), elapsed, first row as JSON (same
  serialiser as the processors). A step that throws prints the exception and
  the run carries on. Exit 0 only if no step threw and nothing was skipped,
  else 1. Note: PaymentSummary is a full-history ORDER BY, so Oracle still
  computes the whole aggregate before the first batch arrives.
- **Backfill** (`BackfillRunner`) needs `ConnectionStrings:AsycudaDb`,
  `ConnectionStrings:Default` **and** `--yes`. `--from`/`--to` are Colombo days,
  meaning Colombo midnight at the start of the day; `--to` is exclusive and
  defaults to now (a future `--to` is capped at now). Chunks of `--chunk-hours`
  (default 24; the last may be shorter), no overlap; each chunk is one
  `SyncWindow` passed to `SyncCycleRunner.RunAsync` with the Worker's processors.
  PaymentSummary is not included.
  - `--limit-cusdecs N` (small trial load): per chunk, writes only the N CusDecs with the lowest
    `CusDecExternalSystemNumber` and only their child rows (`LimitedAsycudaSyncService`; Oracle is
    still read in full). **It never creates or changes the resume row**, so a later full backfill
    does not skip that day. It still reads the row, so it starts from a stored point if that is later.
  - Own row: `AppName = "AsycudaBackfill"`,
    `AppId = a7cca28f-1e58-4668-a14d-0019cc6b04d9` (never change it).
    `LastRunDateTime` = end of the last fully completed chunk. It never reads or
    writes the Worker's or PaymentSummaryWorker's rows.
  - Always prints `current_database()` and host:port, the plan and a warning
    first. Without `--yes` it stops there (exit 2) having written nothing.
  - Resume: if the stored point is later than `--from`, it starts there. If the
    stored point is at or after the end, it does nothing (exit 0). There is no
    flag to ignore the stored point; backfilling an earlier range after a later
    one needs the row's `LastRunDateTime` reset (a DB write: ask first).
  - A chunk that throws or skips rows: records `IsSuccess = false` and `Errors`
    on the backfill row, does not advance `LastRunDateTime`, prints the chunk
    window and the skipped keys, stops the run, exit 1. Steps that ran before
    the failure in that chunk stay committed (idempotent upserts).
  - One progress line per chunk: `[n/N] Colombo <start> to <end> ok | <step>=<rows>, ... | <s>s`.
  - Running it while the service is running is not prevented.

#### Tests and databases

- `cdns_test` was at the old migration `20261216092505` when last checked (read-only)
  on 2026-12-17, so it must be recreated. CI builds its own from scratch.
- Suite on throwaway databases on 2026-12-31: Domain 1, Application 91,
  Infrastructure 1614, none failed or skipped. That needs all four variables:
  `CDNS_TEST_CONNECTION`, `CDNS_EREG_TEST_CONNECTION` (its database is deleted and
  recreated), `CDNS_TEST_CLAIM_CONNECTION` (an empty database) and
  `CDNS_TEST_DB_CONNECTION`.
- `cdns_dev` and `cdns_container_verify` were not re-checked. Whether
  `cdns_container_verify` has been dropped is unknown.

#### Open items

1. **Oracle column types unconfirmed** (no Oracle access so far):
   - `EXIT_NOTE_DETAIL_GENERAL_SEG.VAL_TIM`: read leniently, as a DATE or as
     parseable text.
   - `INSP_ACT_TAB.APR`/`STF`: read as text.
   - `INS_FRD_TAB.FRD_VAL`: read as a decimal. If it is VARCHAR2, every
     inspection/inspect-status row is skipped.
   - `UN_ASYBRK_TRACK.DOC_VER`: a NULL is a skipped row.
   - A wrong guess makes every row of that step skip, which blocks the
     watermark on every cycle.
2. **Historical load:** a first run reads only `FirstRunLookback` (26 h). Loading
   history with `--backfill` needs a separate, deliberate plan (window size,
   Oracle load, when to run it).
3. **Dispatch container key:** see "Open architecture decision" below. Dispatch
   rows use `container_key = CARGO_DISPATCH_TAB.INSTANCE_ID`. Several containers
   in one dispatch therefore collapse to one row (legacy parity), and an
   `INSTANCE_ID` above int range is a skipped row.
4. **Container reconciliation can pick any dispatch row.** `sync_cus_dec_container`
   links orphan statuses with a plain `UPDATE ... FROM`. If a container has only
   several dispatch rows, which one is used is not fixed until the status is synced
   again.
5. **Still open from the 2026-11-26 list:**
   - 6: reconciliation is skipped when the parent batch is empty.
   - 7: the dispatch-flow status ORDER BY lacks `CTN_NBR`.
   - 8: `sync_cus_dec_item` still dedups with `ord ASC`.
6. **Resolved from that list:**
   - 1: dispatch containers are ported.
   - 2: `sync_cus_dec_container_status` links to exactly one container row: the
     `main` one, otherwise the oldest. Unlike the other functions, the newly
     resolved link wins over the stored one, so a status moves to the `main` row
     once that exists. A link is never cleared.
   - 3: overlap on every run.
   - 4: one time zone for both window ends.
   - 5: DATEs converted to UTC before serialising.
   - 8's paging part: items ORDER BY now includes `KEY_ITM_NBR`.

### Re-verifying status (read-only)

```bash
# What is committed vs scratch
git status --short backend/
# Which functions exist where (default_transaction_read_only=on is a safety guard)
PGOPTIONS="-c default_transaction_read_only=on" psql -h localhost -U <user> -d cdns_dev -c \
  "SELECT proname FROM pg_proc WHERE proname LIKE 'sync_%';" \
  -c 'SELECT migration_id FROM "__EFMigrationsHistory" ORDER BY 1;' \
  -c "SELECT indexdef FROM pg_indexes WHERE tablename='cus_dec_container_statuses';"
# Run sync tests against a throwaway DB, never cdns_dev
CDNS_TEST_CONNECTION="Host=localhost;Port=5432;Database=<throwaway>;Username=...;Password=..." \
  dotnet test backend/tests/Cdns.Infrastructure.Tests --filter "FullyQualifiedName~Sync"
```
Notes:
- The EF history table uses snake_case: the column is `migration_id`, not
  `MigrationId`.
- `psql.exe` is at `C:\Program Files\PostgreSQL\18\bin` and is not on PATH.
- Database credentials are in the repo-root `.env`.

## Open architecture decision: cus_dec_containers unique key (as of 2026-12-07)

DO NOT change `sync_cus_dec_container.sql`'s ON CONFLICT key, or add a migration
for it, without the architect's decision. Full reasoning in the project doc
`claude/asycuda-container-sync-notes.md`, section 1. Short version:

Legacy's CusDecContainer duplication bug comes from two Oracle sources
(SAD_CONTAINERS via KEY_RNK, CARGO_DISPATCH_TAB via INSTANCE_ID) writing
incompatible values into the same ContainerKey column, confirmed directly in
legacy's SyncCusDecContainer.sql MERGE statement.

The "obvious" fix (match on container number instead of container_key) is
NOT sufficient on its own:
1. Merges legitimate repeat-dispatch rows, not just bug duplicates.
2. Both sources would overwrite the same row's status/pass-number columns
   on every sync, flipping values depending on which source ran last.
3. If container_number can be NULL/empty, ON CONFLICT won't catch those
   duplicates at all.

Status 2026-12-31: the code and `20261231120057_AddAsycudaSync` implement Option A.
The architect's approval is not recorded in this repo.

Two real options pending architect decision:
- Option A: add a `source` column, key on (external_system_number, source,
  container_key) — minimal, keeps legacy's effective two-rows-per-container
  behavior but makes it explicit.
- Option B: one row per (declaration, container), source-specific columns,
  child table for genuine repeat dispatches — the "correct" redesign.

This has come up and been re-litigated 3 times in conversation already —
don't relitigate again; point back to this note and the project doc instead.


## CusDecInspection: schema decisions + sync function (2026-12-08)

Full reasoning in the project doc `claude/cusdec-inspection-sync-notes.md`.

1. Key columns were already correct before this check (non-nullable, unique
   index already present) — the 2026-12-07 gap-report investigation was wrong
   about this; don't trust an agent-produced gap report without spot-checking
   the actual current file state.
2. `Value` changed from `decimal?` to non-nullable `decimal`, via migration
   `20261208053201_CusDecInspectionValueNotNull`, applied to cdns_dev (now part of
   `20261231120057_AddAsycudaSync`). NULL
   FRD_VAL is coerced to 0 at the Oracle extraction step, matching legacy,
   with a code comment noting the deliberate parity.
3. `sync_cus_dec_inspection` written and applied via migration
   `20261208073317_AddCusDecInspectionSyncFunction` (now part of
   `20261231120057_AddAsycudaSync`) — same per-table pattern
   as container/item (DISTINCT ON dedup on the real key, inline LEFT JOIN,
   narrow ON CONFLICT DO UPDATE). Parent-side reconciliation added to
   sync_cus_dec itself, per the existing two-layer rule (commit f24f409) —
   no global_identity column exists on CusDecInspection, so that
   reconciliation block only backfills cus_dec_id, not global_identity.
4. Verified against a throwaway database (cdns_inspection_verify, dropped
   after use) before the migration was written — dedup, NULL coercion,
   inline join, orphan handling, and reconciliation all confirmed by hand
   via raw psql, independent of EF, before committing to the migration's
   Up()/Down() text.
5. No Oracle-extraction C# code exists yet for this table. The JSON field
   names sync_cus_dec_inspection expects (CusDecExternalSystemNumber,
   InspectionInstanceId, KeyFrdNumber, IssueCode, Description, Value,
   FrdNfr, FrdUni, FrdUbr) are the contract — whoever writes that extraction
   step must match these exactly, or a column silently goes NULL with no
   error. Use a fully-unique paging ORDER BY there (not legacy's
   non-deterministic one — see cusdec-inspection-sync-notes.md §6.4).

Next step: CusDecInspectionSyncProcessorTests, against a throwaway test
database — never cdns_dev.
