# CDNS Rewrite

Monorepo for the CDNS rewrite: an ASP.NET Core 10 backend and a Vite/React frontend.

## Setup

### Prerequisites

- .NET 10 SDK
- Docker Engine/Desktop with Docker Compose v2
- Node.js 22 or later

### Configure the API

The API project folder is `backend/src/Cdns.Api`.

Copy the tracked example to the local development file:

```powershell
Copy-Item backend/src/Cdns.Api/appsettings.Development.example.json backend/src/Cdns.Api/appsettings.Development.json
```

On macOS/Linux:

```shell
cp backend/src/Cdns.Api/appsettings.Development.example.json backend/src/Cdns.Api/appsettings.Development.json
```

Replace the placeholders in `appsettings.Development.json`, especially database, JWT, Turnstile, and cryptographic subscription values. The file is ignored by Git and must never be committed.

The API launch profiles set `ASPNETCORE_ENVIRONMENT=Development`. You may select another environment:

```powershell
$env:ASPNETCORE_ENVIRONMENT="Staging"
dotnet run --project backend/src/Cdns.Api
```

Supported ASP.NET Core precedence, lowest to highest:

1. `appsettings.json`
2. `appsettings.{Environment}.json`
3. User Secrets in Development
4. Environment variables
5. Command-line arguments

Environment variables use `:` as `__` (for example, `Jwt__Secret` or `ConnectionStrings__Default`). Environment variables and command-line arguments may override local JSON values.

For design-time .NET configuration, copy the example and run EF commands from the repository root:

```shell
dotnet ef migrations add <Name> --project backend/src/Cdns.Infrastructure --startup-project backend/src/Cdns.Api
dotnet ef database update --project backend/src/Cdns.Infrastructure --startup-project backend/src/Cdns.Api
```

For the Worker, copy `backend/src/Cdns.Worker/appsettings.Development.example.json` to `appsettings.Development.json` and configure `ConnectionStrings:Default`.

### Start PostgreSQL

The compose file contains local-only PostgreSQL values and does not use a root `.env` file:

```shell
docker compose up -d postgres
docker compose ps
```

The API can also be started through Compose:

```shell
docker compose up -d api
docker compose logs -f api
```

Native API startup:

```shell
dotnet run --project backend/src/Cdns.Api --launch-profile http
```

Frontend startup:

```shell
cd frontend
npm install
npm run dev
```

Open `http://localhost:5173`.

## Configuration key reference

| Key | API JSON location | Example file | Notes |
|---|---|---|---|
| `ConnectionStrings:Default` | `appsettings.json` / `appsettings.Development.json` | `backend/src/Cdns.Api/appsettings.Development.example.json` | PostgreSQL connection string; override with `ConnectionStrings__Default`. |
| `ConnectionStrings:AsycudaDb` | `appsettings.json` / `appsettings.Development.json` | `backend/src/Cdns.Api/appsettings.Development.example.json` | Oracle/ASYCUDA connection string; override with `ConnectionStrings__AsycudaDb`. |
| `Cdns:MemberSubscriptionSecret` | `appsettings.json` / `appsettings.Development.json` | `backend/src/Cdns.Api/appsettings.Development.example.json` | Long random HMAC secret; override with `Cdns__MemberSubscriptionSecret`. |
| `Ereg:UseFake` | `appsettings.json` / `appsettings.Development.json` | `backend/src/Cdns.Api/appsettings.Development.example.json` | Boolean fake-eReg switch; override with `Ereg__UseFake`. |
| `Ereg:FakeValidPassword` | `appsettings.json` / `appsettings.Development.json` | `backend/src/Cdns.Api/appsettings.Development.example.json` | Local fake-eReg password; override with `Ereg__FakeValidPassword`. |
| `Proxy:KnownProxies` | `appsettings.json` / `appsettings.Development.json` | `backend/src/Cdns.Api/appsettings.Development.example.json` | JSON array of forwarded proxy IP addresses. |
| `Proxy:KnownNetworks` | `appsettings.json` / `appsettings.Development.json` | `backend/src/Cdns.Api/appsettings.Development.example.json` | JSON array of forwarded proxy CIDRs. |
| `Jwt:Secret` | `appsettings.json` / `appsettings.Development.json` | `backend/src/Cdns.Api/appsettings.Development.example.json` | HMAC-SHA256 secret of at least 32 bytes; override with `Jwt__Secret`. |
| `Jwt:Issuer` | `appsettings.json` / `appsettings.Development.json` | `backend/src/Cdns.Api/appsettings.Development.example.json` | JWT issuer; override with `Jwt__Issuer`. |
| `Jwt:Audience` | `appsettings.json` / `appsettings.Development.json` | `backend/src/Cdns.Api/appsettings.Development.example.json` | JWT audience; override with `Jwt__Audience`. |
| `Jwt:ExpiryMinutes` | `appsettings.json` / `appsettings.Development.json` | `backend/src/Cdns.Api/appsettings.Development.example.json` | Positive JWT lifetime in minutes; override with `Jwt__ExpiryMinutes`. |
| `Turnstile:SecretKey` | `appsettings.json` / `appsettings.Development.json` | `backend/src/Cdns.Api/appsettings.Development.example.json` | Cloudflare Turnstile server secret; override with `Turnstile__SecretKey`. |
| `Admin:DemoAdminPassword` | `appsettings.json` / `appsettings.Development.json` | `backend/src/Cdns.Api/appsettings.Development.example.json` | Admin demo-password migration value; override with `Admin__DemoAdminPassword`. |
| `Logging:LogLevel:Default` | `appsettings.json` / `appsettings.Development.json` | `backend/src/Cdns.Api/appsettings.Development.example.json` | Default log level. |
| `Logging:LogLevel:Microsoft.AspNetCore` | `appsettings.json` / `appsettings.Development.json` | `backend/src/Cdns.Api/appsettings.Development.example.json` | ASP.NET Core log level. |

Frontend-only build configuration:

| Key | Location | Notes |
|---|---|---|
| `VITE_TURNSTILE_SITE_KEY` | Vite `import.meta.env` | Public Turnstile site key only; not a server secret. |

## Gitignore

`appsettings.Development.json` and other `appsettings.*.json` environment files are ignored. `appsettings.json` and files ending in `.Development.example.json` remain tracked. No root `.env` file is used.

## Health and troubleshooting

- API health: `http://127.0.0.1:5030/health`
- Postgres status: `docker compose ps`
- Container logs: `docker compose logs postgres`
- Reset local Postgres volume: `docker compose down -v && docker compose up -d`

If EF reports `ConnectionStrings:Default is not configured`, verify `backend/src/Cdns.Api/appsettings.Development.json` or set `ConnectionStrings__Default` as an environment variable.
