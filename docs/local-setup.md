# Local setup

## Prerequisites

- .NET SDK 10.0.x (`global.json` pins 10.0.401 with `latestFeature` roll-forward)
- SQL Server LocalDB instance named `MSSQLLocalDB` (verify with `sqllocaldb info`)
- Node.js 20+ (Node 24 recommended) and npm
- EF CLI: `dotnet tool install --global dotnet-ef --version 10.0.15`

## First run

```powershell
cd C:\Users\acer\source\repos\SaasTenant

# Restore + build
dotnet restore SaasTenant.slnx
dotnet build SaasTenant.slnx

# Create the development database and tables
dotnet ef database update --project src/SaasTenant.Infrastructure --startup-project src/SaasTenant.Api

# Start the API
dotnet run --project src/SaasTenant.Api
```

Open `https://localhost:7284/scalar` for interactive API docs. The `https` launch profile binds HTTPS on `7284` and HTTP on `5135`; the Scalar UI has a Bearer token input.

## Secrets

The committed `Jwt:SigningKey` is a development placeholder. Replace it locally:

```powershell
dotnet user-secrets init --project src/SaasTenant.Api
dotnet user-secrets set "Jwt:SigningKey" "$( -join ((48..57) + (97..122) | Get-Random -Count 64 | ForEach-Object {[char]$_}))" --project src/SaasTenant.Api
```

Connection string can be overridden the same way:

```powershell
dotnet user-secrets set "ConnectionStrings:Default" "Server=...;Database=SaasTenant;..." --project src/SaasTenant.Api
```

For a deployed instance, also force secure refresh cookies (loopback dev is intentionally exempt so the Vite HTTP proxy works):

```powershell
dotnet user-secrets set "RefreshTokens:ForceSecureCookie" "true" --project src/SaasTenant.Api
```

## Frontend

```powershell
cd web
npm install
npm run dev
```

Vite runs at `http://localhost:5173` and proxies `/api` to the API's local HTTPS port (`https://localhost:7284`, with certificate checks disabled for the dev cert), so no CORS workaround is needed in development.

Run `npm test` for the Vitest suite and `npm run build` for a strict TypeScript production build.

## Tests

```powershell
dotnet test SaasTenant.slnx
```

Integration tests use `appsettings.Testing.json` and the `SaasTenant_Tests` LocalDB database, which they delete and recreate on each run. Do not point that file at a database you care about.

## Common issues

- **"Cannot drop the database"** — close other connections to `SaasTenant_Tests`, or re-run `dotnet test`.
- **401 on protected endpoints** — confirm the token is sent as `Authorization: Bearer <token>` and that the signing key used to create it matches `Jwt:SigningKey`.
- **EF tool/runtime version warning** — run `dotnet tool update --global dotnet-ef --version 10.0.15`.
