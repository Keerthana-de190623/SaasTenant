<div align="center">
  <img src="web/public/saastenant-logo.svg" alt="SaasTenant — Owned by Keerthana Devi" width="560" />
</div>

# SaasTenant — Multi-Tenant SaaS Foundation

A compact, production-shaped multi-tenant SaaS starter built with **.NET 10 / ASP.NET Core Minimal APIs**, **EF Core 10 + SQL Server**, and a **React 19 + TypeScript (Vite)** dashboard.

Organizations self-register, receive an isolated workspace, and manage tenant-scoped `Project` records. The sample entity exists to make data isolation demonstrable: Tenant A can never read or modify Tenant B's data, even though both tenants share the same database and tables.

## Live links

- **GitHub:** https://github.com/Keerthana-de190623/SaasTenant
- **Frontend (Vercel):** https://saastenant.vercel.app
- **API docs (local):** https://localhost:7284/scalar

> The Vercel deployment hosts the React dashboard. The .NET API and SQL Server are not hosted there; see [`docs/deployment.md`](docs/deployment.md) for what is needed to make the deployed UI fully functional.

## Tech stack

| Layer | Technology |
|---|---|
| Backend | .NET 10, ASP.NET Core Minimal APIs, JWT bearer auth |
| Persistence | EF Core 10, Microsoft SQL Server (LocalDB for development) |
| Frontend | React 19, TypeScript, Vite, TanStack Query, React Router, Tailwind CSS v4 |
| Tests | xUnit, WebApplicationFactory (real SQL Server), Vitest |
| Tooling | EF Core migrations, Scalar/OpenAPI, GitHub Actions |

## Core features

- Tenant self-registration with a tenant admin account in a single atomic transaction.
- Email/password login returning a JWT carrying `sub`, `tenant_id`, `email`, and `role`.
- Tenant-scoped `Project` CRUD with pagination, search, and `If-Match` optimistic concurrency.
- Role-based authorization: members can read/create/update projects; only tenant admins can delete them and view audit history.
- Rotating refresh tokens stored only as SHA-256 hashes in an httpOnly/Strict cookie, with family reuse detection and server-side logout.
- Tenant-scoped audit trail written in the same transaction as project changes.
- Defense-in-depth tenant isolation (see below).
- RFC 7807 `ProblemDetails` errors, CORS, rate limiting on auth endpoints, OpenAPI/Scalar docs.
- Admin-only Security dashboard that runs repeatable attack probes through the real API pipeline and shows PASS/CHECK results.
- React dashboard with protected routes and a typed API client.

## How tenant isolation works

All tenants share one database and one set of tables. Isolation is enforced in four independent layers:

1. **JWT claim → ambient tenant context.** `TenantResolutionMiddleware` reads `tenant_id` from the validated token and sets a scoped `ITenantContext` before the endpoint runs.
2. **EF Core global query filters.** Every tenant-scoped entity (`Project`, `ApplicationUser`, `RefreshToken`, `AuditLog`) has `TenantId == currentTenantId`, so every query is scoped automatically. No tenant id appears in URLs.
3. **SaveChanges interceptor.** New tenant-scoped rows are stamped with the current tenant id; any modified/deleted row with a mismatched `TenantId` is rejected.
4. **Fail closed.** An empty tenant context means no rows are visible and writes throw. Anonymous endpoints (register/login/health) are explicitly allowlisted.

Cross-tenant reads return `404`, not `403`, so resource existence is not leaked.

Request flow:

```
HTTP request
  → Authentication (JWT validation)
  → Authorization ([Authorize] / AllowAnonymous)
  → TenantResolutionMiddleware (sets ITenantContext from tenant_id claim)
  → Endpoint handler
  → EF Core (query filter + SaveChanges interceptor)
  → SQL Server
```

## Solution layout

```
SaasTenant.slnx
├── src/
│   ├── SaasTenant.Domain/          entities, enums, ITenantScoped, ITenantContext
│   ├── SaasTenant.Infrastructure/  DbContext, configurations, interceptor, migrations
│   └── SaasTenant.Api/             endpoints, auth, middleware, DTOs, appsettings
├── tests/
│   ├── SaasTenant.Api.Tests/       integration tests against SQL Server LocalDB
│   └── SaasTenant.Infrastructure.Tests/
├── web/                            React + TypeScript dashboard
└── docs/
```

## Quick start

Prerequisites: .NET SDK 10.0.x, SQL Server LocalDB (instance `MSSQLLocalDB`), Node 20+ (Node 24 recommended).

```powershell
# 1. Apply database migrations
dotnet ef database update --project src/SaasTenant.Infrastructure --startup-project src/SaasTenant.Api

# 2. Run the API (https://localhost:7284, http://localhost:5135)
dotnet run --project src/SaasTenant.Api --launch-profile https

# 3. Run the frontend (separate terminal)
cd web
npm install
npm run dev

# 4. Run tests
dotnet test SaasTenant.slnx
cd web && npm test
```

The Vite dev server runs at `http://localhost:5173` and proxies `/api` to the API's HTTPS port. If that port is occupied, use `npm run dev -- --port 5174`; both origins are allowed by the default CORS config. API docs are available at `https://localhost:7284/scalar`.

### Live demo and security walkthrough

- [`docs/demo.md`](docs/demo.md) — two-tenant live demo, accounts, and why the design is competitive in 2026.
- [`docs/security.md`](docs/security.md) — firewall, headers, rate limits, the Security dashboard page, and the attack simulation script.
- [`docs/deployment.md`](docs/deployment.md) — Vercel frontend deployment and what is needed to host the .NET API.

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\seed-demo.ps1
powershell -ExecutionPolicy Bypass -File .\scripts\attack-simulation.ps1
```

### Configuration

- `ConnectionStrings:Default` — SQL Server connection string (LocalDB by default).
- `Jwt:Issuer`, `Jwt:Audience`, `Jwt:SigningKey`, `Jwt:AccessTokenMinutes`.
- `RefreshTokens:CookieName`, `RefreshTokens:Days`, `RefreshTokens:ForceSecureCookie`, `RefreshTokens:CsrfHeaderName/Value` — session cookie settings. Set `ForceSecureCookie` to `true` behind TLS in production.
- `Cors:AllowedOrigins` — frontend origin(s).
- `Firewall:MaxRequestBodySizeBytes`, `Firewall:DeniedIpRanges`, `Firewall:AllowedIpRanges` — request firewall settings.
- `SecuritySimulation:BaseUrl` — API address used by the dashboard's server-side attack probes (default `http://localhost:5135`).
- `VITE_API_URL` — frontend build-time API base URL. Locally it defaults to the Vite `/api` proxy; on Vercel set it to the hosted API URL.

Override secrets locally with .NET user-secrets instead of editing `appsettings.json`:

```powershell
dotnet user-secrets init --project src/SaasTenant.Api
dotnet user-secrets set "Jwt:SigningKey" "<a-long-random-value>" --project src/SaasTenant.Api
```

## API endpoints

| Method | Path | Auth | Description |
|---|---|---|---|
| POST | `/api/auth/register` | anonymous | Create tenant + admin, returns JWT |
| POST | `/api/auth/login` | anonymous | Authenticate, returns JWT + refresh cookie |
| POST | `/api/auth/refresh` | refresh cookie + CSRF header | Rotate session, return a new JWT |
| POST | `/api/auth/logout` | refresh cookie + CSRF header | Revoke the token family |
| GET | `/api/auth/me` | Bearer | Current user and tenant |
| GET | `/api/projects?page=1&pageSize=20&search=` | Bearer | Tenant-scoped paged list |
| GET | `/api/projects/{id}` | Bearer | Get one project (includes `rowVersion`/ETag) |
| POST | `/api/projects` | Bearer | Create project |
| PUT | `/api/projects/{id}` | Bearer + `If-Match` | Update project; stale version → `409` |
| DELETE | `/api/projects/{id}` | Bearer + TenantAdmin + `If-Match` | Delete project; stale version → `409` |
| GET | `/api/audit?page=1&pageSize=50` | Bearer + TenantAdmin | Tenant-scoped audit trail |
| POST | `/api/security/simulate` | Bearer + TenantAdmin | Run fixed attack probes and return a PASS/CHECK report |
| GET | `/health` | anonymous | Health check |

## Verification of isolation

`TenantIsolationTests.Tenant_A_Cannot_Read_Or_Modify_Tenant_B_Projects` registers two tenants, creates one project for each, then proves that Tenant A cannot list, read, update, or delete Tenant B's project. The tests run against a real SQL Server database (`SaasTenant_Tests`), not an in-memory provider.

### Verified results

| Check | Result |
|---|---|
| `dotnet build SaasTenant.slnx` | 0 warnings, 0 errors |
| `dotnet test SaasTenant.slnx` | 23 passed, 0 failed |
| `npm run build` (web) | passed |
| `npm test` (web) | 10 passed, 0 failed |
| Live two-tenant API check | passed (cross-tenant read/update/delete → `404`) |
| Live terminal attack simulation | 8/8 probes passed plus rate-limit `429`s |
| Live dashboard simulation endpoint | 9/9 probes passed twice back-to-back; anonymous call → `401` |
| Dashboard `/security` route | `200`, admin-only link, endpoint in OpenAPI |
| Live refresh/CSRF/audit check | `200` refresh, `200` audit list, `403` without CSRF header |
| Live concurrency probe | first update `200`, stale update `409`, stale delete `409` |
| Vite `/api` proxy → HTTPS API | GET + POST verified |

## Resume highlights

- Designed and implemented row-level multi-tenancy with EF Core global query filters, JWT-derived tenant context, and a `SaveChanges` interceptor that blocks cross-tenant writes.
- Built JWT authentication with atomic tenant registration, PBKDF2 password hashing, and fail-closed tenant resolution middleware.
- Implemented tenant-scoped REST CRUD with ProblemDetails errors, pagination, validation, rate limiting, named authorization policies, and OpenAPI/Scalar documentation.
- Created a React + TypeScript dashboard with protected routes, TanStack Query, and centralized 401 handling.
- Implemented rotating httpOnly refresh sessions with hash-only storage, family reuse detection, CSRF protection, and server-side logout.
- Added SQL Server `rowversion` optimistic concurrency with `If-Match`/ETag and `409` conflict handling.
- Built a tenant-scoped audit trail committed atomically with project writes and exposed only to tenant admins.
- Added an admin-only security dashboard and API endpoint that run repeatable attack probes through the real HTTP pipeline, with rate-limit-safe server-side execution.
- Wrote xUnit integration tests against real SQL Server proving tenant isolation, refresh reuse detection, concurrency conflicts, and audit isolation, plus Vitest tests for in-memory tokens and refresh-on-401.
- Managed EF Core Code First migrations and GitHub Actions CI.

## Scope / non-goals

Not included in this MVP: billing, invitations/user management UI, role management beyond `TenantAdmin`, per-tenant databases, soft delete, and tenant offboarding.
