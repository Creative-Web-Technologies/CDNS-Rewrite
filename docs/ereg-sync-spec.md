# eReg sync rewrite: spec (gaps, bugs and decisions)

Source: investigation of legacy `cdnsmaster` (`ERegDataSyncService` + SP `SyncMasterMemberDetail`) and read-only profiling of the eReg MariaDB on 2026-12-01. Bug numbers (#1–#22) refer to `docs/ereg-sync-legacy-analysis.md` in the legacy repo.

## The parity rule
> Given the same eReg `trade_users` data, the rewrite produces the same Company, Member, MemberUser and CompanyMemberMapping outcome as legacy, **except** for the deviations in sections B and C.

## A. Keep exactly as legacy

| # | Behaviour |
|---|---|
| A1 | Source = `customs_web_db.trade_users WHERE status = 1`, columns `id, username, company, tin` only (the table also holds passwords; never read other columns) |
| A2 | One eReg row → one Company + one Member + one MemberUser + one mapping |
| A3 | Company matched on eReg `id` (`ERegSystemReferenceNumber`); on match update `CompanyName`, `TinNumber` |
| A4 | Member / MemberUser matched on email (`username`); empty username → row skipped |
| A5 | New member defaults: `MemberType = CompanyMasterMember (2)`, `NotificationEmail = email`, `RequiredEregVerification = true`, `IsActiveOtp = false`, `DefaultSubscriptionType = 1`, blank first name. **User status NotActive (0), not legacy Active (1)**: see B1 |
| A6 | Mapping is insert-only; existing mappings never changed |
| A7 | Full reload every run (eReg has no change-tracking column; ~81.5k rows) |
| A8 | Email matching case- and space-insensitive. Architect decision: email is **stored** as `lower(trim(email))` (no separate normalised column). Every other path that saves or searches member emails must apply the same rule |
| A9 | Downstream semantics unchanged: signup TIN check statuses 1–6, master first login calls eReg API only while `RequiredEregVerification = true` |
| A10 | `TinNumber` = first 9 chars of trimmed TIN, via one function `DeriveTinMatchKey`; full TIN stored as `TinRaw` |
| A11 | Same email on two eReg rows → ONE Member/MemberUser mapped to BOTH companies (this is what legacy does when the rows are on different pages) |

## B. Fix (deviations, no product decision needed)

| # | Legacy bug | Rewrite behaviour |
|---|---|---|
| B1 | Seeds `Password = PasswordSalt = ActivationCode = '1234'` (account takeover) | Password and salt NULL, activation code 0, user NotActive until eReg activation (columns made nullable in `EregSyncSchema`) |
| B2 | Short/NULL TIN aborts the whole run | Validate per row; reject + record; continue |
| B3 | Duplicate email inside a page rolls back the whole page | Dedupe by normalised email in staging (A11); never fail the batch for it |
| B4 | Failures silent | Run recorded in `task_schedule_app_details` (AppName `EReg`, IsSuccess, Errors); counts logged every run; `--ereg-sync-once` exits 1 on failure. Alerting not built yet |
| B5 | `LIMIT/OFFSET` without `ORDER BY` | Keyset paging `WHERE id > @lastId ORDER BY id` |
| B6 | PII dump files, full payload in error log | No dump files; errors log eReg `id` + reason only |
| B7 | No unique keys on match columns | Unique constraints + `INSERT … ON CONFLICT`; advisory lock so runs never overlap |
| B8 | No trim/normalisation | Trim all inputs; email stored `lower(trim())` (see A8) |
| B9 | `Console.ReadLine()`, dead code | Not carried over |
| B10 | Activation overwrites `CreatedDateTime` | Not the sync's concern; keep `CreatedDateTime` untouched by sync |
| B15 | Sync DB account can read eReg passwords | Explicit column list; ask eReg for a column-restricted account |
| B16 | MariaDB 5.5.52, latin1, zero dates | Explicit columns, no date columns; test connector/TLS against 5.5 |
| B17 | Full TIN lost | Store `TinRaw`; flag 12-digit-NIC and unrecognised TIN shapes in the run report |
| B18 | 0 rows from eReg would silently do nothing | Run fails with an error, writes nothing, failure recorded |

## C. Decisions (provisional defaults used in the build)

| # | Question | Build default |
|---|---|---|
| D1 | User deactivated/removed in eReg | Legacy (do nothing). Report count of CDNS companies whose eReg id is no longer active |
| D2 | Sync re-activating suspended companies | FIX: Active only on insert, never on update |
| D3 | Existing non-master member's email appears in eReg | Do NOT half-promote: skip and count (`existing_members_skipped`). The company is still created but not linked. No `PromoteFully` option built |
| D4 | One Company per eReg row vs per TIN | Legacy (per eReg row) |
| D5 | eReg email changes for the same `id` | Legacy (new member); report it |
| D6 | Soft-deleted mapping | Not revived |
| D7 | TIN truncation | Legacy rule in `DeriveTinMatchKey`, `TinRaw` stored, risky shapes flagged |
| D8 | Trigger | Run-once CLI + scheduled `BackgroundService` (disabled by default) |

## eReg source facts (MariaDB 5.5.52, latin1)

`customs_web_db.trade_users`: `id bigint(20) unsigned PK auto_increment`, `username varchar(45) NOT NULL`, `password varchar(45)`, `company varchar(100) NOT NULL`, `tin varchar(45) NOT NULL`, `verification varchar(45)`, `status int(1) unsigned default 0`, `flag varchar(5)`, `createddate/submitteddate/validateddate/checkeddate/tinexpdate date default '0000-00-00'`, `validatedby varchar(100)`, `checkedby varchar(100)`, `submittedtime varchar(100)`, `password_n varchar(200)`, `unlockrequest varchar(5)`, `unlockreason varchar(200)`, `rejectreason varchar(200)`. PK on `id` only.

Rows: ~81.5k; status 1 ≈ 80,749, status 0 ≈ 748. TIN lengths (active): 9: 77,516 · 10: 801 · 11: 1,103 · 12: 1,257 · 13: 37 · 14: 24 · 15: 17; none < 9; shapes include `123456789-X`, `123456789-XXXX`, `123456789V` (old NIC), 12-digit (new NIC). 9-char collisions: 615 suffix variants, 57 unrelated taxpayers (NIC), 59 unclear. 41 duplicated usernames (after lower/trim). 5,137 usernames contain uppercase. 2 usernames not email-shaped.

## Test cases

Single row; rerun (idempotent); renamed company; same new email x2 in one batch; same existing email x2; existing email + new eReg id (one member, two mappings); existing normal member (D3); email case/space variants; suspended company re-synced (stays suspended); empty batch; two eReg ids same TIN; TIN < 9 / empty (rejected, run continues); 9-digit, `-X`, `-XXXX`, `V`, 12-digit NIC, two NICs sharing first 9; leading-zero TIN; non-email username; `status = 0` excluded; user removed between runs (reported, untouched); soft-deleted mapping not revived; failure mid-run (rollback, run marked failed, last-success time not advanced); concurrent run blocked by lock.
Automated: `tests/Cdns.Infrastructure.Tests/Sync/EregSyncRunnerTests.cs` (11 integration tests, real Postgres) and `tests/Cdns.Application.Tests/Sync/` (TIN and row-cleaning unit tests). Note: `last_run_date_time` records the last attempt; success is `is_success`.
