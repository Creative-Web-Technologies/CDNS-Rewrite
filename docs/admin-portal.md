# CDNS Admin Portal

## Routes and pages

The portal uses BrowserRouter and supports legacy hash routes. `#/admin` is the dashboard; legacy `#/screens/163` redirects to it. `#/member` and `#/master` remain workspace stubs.

The admin navigation contains:

1. Home dashboard
2. Ready to Process
3. Ready to Process Setting
4. Directorate
5. Employee
6. Office Code
7. Subscription
8. Security Group
9. User Group Mapping
10. Group Access Control
11. Member Login Details
12. Subscription Details
13. Disclaimed CusDecs
14. Task Scheduler / Data Sync
15. User Roles & Permissions
16. System Settings

Resource pages load their records from the API and provide search, pagination, CSV export, and loading/empty/error states. Employee and Office Code search and pagination are server-side through `GET /api/admin/portal/employees/search` and `GET /api/admin/portal/office-codes/search`; other resource pages currently search and paginate the rows returned by their endpoints in the browser. Dates are formatted as `DD/MM/YYYY HH:mm`; numeric values use thousands separators. Profile theme preference is stored in browser local storage.

The Disclaimed CusDecs report is available at `#/reports/disclaimed` and uses server-side search and pagination. It lists a declaration when either disclaimer has a member with a non-excluded subscription linked to a non-deleted company. A missing disclaimer timestamp is shown as `Not recorded`; an absent disclaimer is shown as `Not disclaimed`.

## API endpoints

The dashboard uses the four existing endpoints and leaves their count definitions unchanged:

- `GET /api/admin/dashboard/cusdec-acknowledgement`
- `GET /api/admin/dashboard/member-details`
- `GET /api/admin/dashboard/subscription-status`
- `GET /api/admin/dashboard/sync-status`

Admin resource reads are provided under `/api/admin/portal`: `employees`, `employees/search`, `departments`, `office-codes/search`, `rules`, `consignee-options`, `declarations`, `subscription-requests`, `members`, `company-member-mappings`, `company-member-mappings/options`, `master-data`, `reports`, `disclaimed-cusdecs/search`, `audit-log`, `notifications`, `task-scheduler`, `roles-permissions`, `roles-permissions/functions`, `settings`, `profile`, `subscriptions`, `groups`, and `user-group-mappings`.

Supported writes include employee, employee password reset, department, Office Code, rule, declaration status, subscription-request decision, member status, company-member mapping, master data, SMTP settings, profile, role permissions, security group, and user-group mapping operations. The task-scheduler page displays existing sync state; it does not trigger jobs.

## Authorization and antiforgery

Admin resource reads under `/api/admin/portal` and all dashboard endpoints require authentication, an active employee account, and the `CDNS.AdminPortal.Read` permission. Mutations require `CDNS.AdminPortal.Manage`, model validation, and antiforgery validation via `X-CSRF-TOKEN`. Obtain the token from `GET /api/admin/security/antiforgery`; the API helper sends credentials and the token for subsequent writes.

Use `/AdminLogin` for Admin accounts. The form submits the username, password, and Turnstile verification directly to `POST /api/admin/auth/login`, which only accepts employee accounts; it does not call the Member login first, so Member and Master accounts receive the normal invalid-credentials message. The Turnstile widget is reset after every attempt. The returned JWT is used for Admin API requests. `GET /api/admin/auth/me` validates the current Admin identity. Configure `Jwt:Secret`, `Jwt:Issuer`, `Jwt:Audience`, and `Jwt:ExpiryMinutes` in local or deployment configuration; the secret must be at least 32 bytes. The development settings example uses Cloudflare's public test site/secret key pair; production must use a matching site key and secret from the same Cloudflare configuration.

The repository did not contain the referenced `UserAuthorize` and `AccessAuthorize` attributes. The portal adds them in `backend/src/Cdns.Api/Authorization/`. `UserAuthorize` checks the JWT subject against the active admin account; `AccessAuthorize` checks the current user's group mapping and active permission function in the existing access-control tables.

`20261117095000_SeedAdminPortalPermissions` creates the `CDNS.AdminPortal.Read` and `CDNS.AdminPortal.Manage` permission functions and assigns them to existing, non-deleted groups named `ADMIN`. Its migration-owned provenance table records only rows inserted by this migration so `Down()` preserves pre-existing permissions. The provenance table is not part of the application model, so no model snapshot change is required. Verify production group names and role assignments before deployment; other groups must be granted permissions through role management before using the portal. Databases that applied an earlier version of this migration before the provenance table existed cannot safely roll it back automatically; `Down()` now fails explicitly instead of deleting potentially pre-existing permission data.

## Workflow caveats for review

- Approving a subscription request updates its status and responder metadata only. The current request entity does not identify a subscription to provision, so provisioning remains with the existing workflow.
- Rejecting a declaration requires a reason. The server only accepts processing changes for declarations that are still pending.
- Directorate names, security-group names, office codes, employee email addresses, and company-member mappings are checked for duplicates. A directorate with non-deleted employees assigned cannot be deleted; employee counts are shown in the directorate and master-data lists.
- The dedicated Office Code page uses server-side search/pagination, checks code uniqueness case-insensitively, and soft-deletes records. The migration-owned sample `General Imports` / `CBHQ1` is inserted only when no active office codes exist.
- Rule-consignee and employee-group replacement operations are performed in database transactions so a failed save does not leave assignments partially removed.
- Employee records and login accounts are separate. The API can suspend or reactivate an existing account and set an administrator-supplied temporary password (minimum 12 characters), which is stored using the existing password hasher. This repository has no supported admin account-invitation or activation-email resend workflow; those actions are not simulated by the portal.
- Role permissions are selected by name in a searchable dual-list; the API receives the selected IDs. The `ADMIN` role cannot be renamed or deleted, and the API refuses to remove either portal permission from it.
- Reports currently expose aggregate counts from existing tables. The sync page is read-only and derives failure details from the latest matching system error log; it does not start or reschedule jobs.
- Dashboard count and status definitions remain those in `DashboardController`; in particular, existing overlap and filtering behavior has not been silently redefined.
- The pre-existing, untracked `20261116150000_AddDashboardDemoData` migration inserts demo records. It was left unchanged as requested; review its application status and contents before deploying migrations to a production database.

## Migration

| Migration | Purpose | Reversible |
|---|---|---|
| `20261117095000_SeedAdminPortalPermissions` | Seed portal read/manage permission functions and grant them to existing `ADMIN` groups; track inserted rows for safe rollback | Yes for databases migrated with the provenance ledger |
| `20261118103000_SeedDemoEmployees` | Add three sample employee records and their portal accounts when missing; track inserted rows for rollback | Yes; removes only rows inserted by this migration |
| `20261118114000_SeedDemoOfficeCode` | Add `General Imports` / `CBHQ1` only when there are no active Office Codes; track the inserted ID for rollback | Yes; refuses rollback while the sample is assigned to a Ready to Process Setting |
| `20261130150000_SeedDisclaimedCusDecReportDemoData` | Add one one-sided disclaimed CusDec linked to the existing demo member and company | Yes; removes only CusDec `91016` |

Apply pending migrations from the solution root with:

```powershell
dotnet ef database update --project backend\src\Cdns.Infrastructure\Cdns.Infrastructure.csproj --startup-project backend\src\Cdns.Api\Cdns.Api.csproj
```
