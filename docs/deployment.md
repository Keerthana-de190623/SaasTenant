# Deployment notes

## What Vercel hosts

Vercel hosts the **React + Vite dashboard only**. The ASP.NET Core API and SQL Server LocalDB cannot run on Vercel, so a deployed frontend needs a separately hosted API before login, projects, audit, and the security simulation can work.

## Vercel setup

The repository root contains `vercel.json`, which builds `web/` and serves `web/dist` with a single-page-app rewrite.

Set this environment variable on the Vercel project:

```text
VITE_API_URL = https://<your-hosted-api>/api
```

Then add the deployed Vercel origin to `Cors:AllowedOrigins` on the API and set `RefreshTokens:ForceSecureCookie = true` when the API is served over HTTPS behind a proxy.

## Hosting the API

The API needs a .NET-capable host plus a real SQL Server instance, for example:

- Azure App Service + Azure SQL Database
- a Windows container/VM with SQL Server
- another host that supports ASP.NET Core and a SQL Server connection

Run migrations against that database, then override these settings with environment variables or secrets:

- `ConnectionStrings:Default`
- `Jwt:SigningKey`
- `Jwt:Issuer` / `Jwt:Audience`
- `RefreshTokens:ForceSecureCookie`
- `Cors:AllowedOrigins`
- `SecuritySimulation:BaseUrl` (the API's own HTTP/HTTPS address)

## Current local demo

For a full working demo, keep using the local stack:

```powershell
dotnet run --project src/SaasTenant.Api --launch-profile https
cd web && npm run dev
```

Local accounts:

- `acme@saastenant.local` / `Acme12345!`
- `globex@saastenant.local` / `Globex12345!`
