# Security hardening and attack simulation

> No application is "unhackable". This document describes a practical, testable baseline for an MVP and is honest about what is deliberately out of scope.

## Controls in the API pipeline

Pipeline order in `Program.cs`:

```text
SecurityHeadersMiddleware
ExceptionHandler / StatusCodePages
FirewallMiddleware
Routing → CORS → Authentication → Authorization → RateLimiter → TenantResolution → Endpoint
```

### 1. Request firewall (`FirewallMiddleware`)

Configured by the `Firewall` section of `appsettings.json`:

```json
"Firewall": {
  "MaxRequestBodySizeBytes": 1048576,
  "DeniedIpRanges": [],
  "AllowedIpRanges": []
}
```

It rejects, with RFC 7807 responses:

| Check | Result | Attack reduced |
|---|---|---|
| IP in `DeniedIpRanges` | `403` | Known hostile client |
| IP not in `AllowedIpRanges` (when configured) | `403` | Unapproved networks |
| `..`, encoded `%2e%2e`, `\`, null/control chars in raw target | `400` | Path traversal / file probing |
| Method outside `GET/POST/PUT/DELETE/PATCH/OPTIONS/HEAD` | `405` | `TRACE`/`CONNECT` probing |
| `Content-Length` over limit | `413` | Payload floods |
| Chunked body over limit while streaming | `413` | Bypassing `Content-Length` checks |

Deny always wins over allow. `RemoteIpAddress` is used directly; `X-Forwarded-For` is intentionally **not** trusted because nothing in this MVP validates a trusted proxy chain. Put a real reverse proxy in front of production and configure forwarded headers there.

### 2. Security headers (`SecurityHeadersMiddleware`)

Every response, including error responses, gets:

- `X-Content-Type-Options: nosniff`
- `X-Frame-Options: DENY`
- `Referrer-Policy: no-referrer`
- `Permissions-Policy` disabling camera/microphone/geolocation
- `Cross-Origin-Opener-Policy: same-origin`
- `Cross-Origin-Resource-Policy: same-origin`
- `Content-Security-Policy` with `frame-ancestors 'none'` and `object-src 'none'`
- `Strict-Transport-Security` in Production only

### 3. Rate limiting

Two fixed-window policies are registered:

- `auth`: 100 requests/minute on register/login/refresh/logout (`auth` policy).
- `api`: 300 requests/minute per client IP on authenticated API groups.

Rejections are `429` ProblemDetails, not bare status codes.

### 4. Existing application-layer protections

- JWT validation: issuer, audience, lifetime, signing key with stable `kid`, `ClockSkew = 0`.
- Passwords: PBKDF2 via `IPasswordHasher<T>`; no plaintext storage.
- Tenant isolation: signed `tenant_id` claim → scoped context → EF query filters → write interceptor.
- Authorisation: `TenantAdminOnly` policy on destructive project operations and audit history.
- Input handling: DataAnnotations validation, enum parsing for status, malformed JSON mapped to `400` ProblemDetails.
- Persistence: EF Core parameterises queries, so search/name values are never concatenated into SQL.
- Frontend: React escapes rendered text by default; the typed client does not build SQL or HTML.

### 5. Session, concurrency and audit protections

- Refresh tokens are random 256-bit values; only their SHA-256 hashes are stored. A DB dump cannot be replayed as a cookie.
- Cookies are `HttpOnly`, `SameSite=Strict`, and scoped to `/api/auth`. They are `Secure` for non-loopback HTTPS requests; set `RefreshTokens:ForceSecureCookie = true` in production so cookies stay secure even behind a TLS-terminating proxy.
- Refresh and logout require `X-Requested-With: SaasTenant.Web`. A cross-site form cannot set a custom header, and CORS does not expose the response to another origin.
- Rotation is atomic: replaying an old token revokes the whole family, and logout revokes all successors.
- The access token lives only in browser memory. A 401 triggers one shared refresh request and a single retry; if that fails, local state is cleared.
- `If-Match` + SQL Server `rowversion` prevent lost updates; stale writes return `409`.
- Audit events are written with the business transaction and are query-filtered to the current tenant.

## Run the attack simulation

### From the dashboard

Sign in as a tenant admin and open **Security** in the dashboard (`/security`). The **Run attack simulation** button calls `POST /api/security/simulate`, which executes the probes server-side through the real HTTP pipeline and returns a report with each probe's observed status, expected status, PASS/CHECK result, and a short explanation. The page also shows the execution time and how many login attempts returned `429`.

The endpoint is `TenantAdmin`-only so anonymous users cannot consume the auth rate-limit budget. It self-calls the API through the named `SecuritySimulation` HttpClient, whose base URL comes from `SecuritySimulation:BaseUrl` (default `http://localhost:5135`). Keep the API's HTTP port running for the dashboard probe. Browser `fetch` cannot send `TRACE`, so running the probes server-side also avoids browser restrictions hiding real firewall behavior.

The malformed-body probe targets an authenticated `/api/projects` request, not `/api/auth/login`. The final rate-limit probe deliberately saturates the auth limiter, so testing malformed JSON on a login request would return `429` on a repeat run and produce a false negative.

The final probe sends 105 invalid logins from the API server's IP. Login/refresh from that machine may return `429` for about a minute; the page warns before the run.

### From the terminal

With the API running:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\attack-simulation.ps1
```

It exercises: malformed JSON, encoded path traversal, unexpected method, oversized body, forged JWT, SQL-injection-shaped search, XSS-shaped search, security headers, and a 120-request login burst to trigger `429`. Example output:

```text
[PASS] Malformed JSON body                   -> 400 (expected 400)
[PASS] Encoded path traversal                 -> 400 (expected 400)
[PASS] Unexpected HTTP method                 -> 405 (expected 405)
[PASS] Oversized request body                 -> 413 (expected 413)
[PASS] Forged JWT                             -> 401 (expected 401)
[PASS] SQL injection in search                -> 200 (expected 200)
         totalCount for injection string = 0 (expect 0)
[PASS] XSS payload in search                  -> 200 (expected 200)
         raw <script> present in response = False (expect False)
```

The script is a **simulation**, not a penetration test. It proves the cheap, common controls behave as designed.

## Deliberately out of scope for this MVP

- Full WAF / bot management / geo-blocking at the edge.
- TLS termination, certificate rotation and HSTS preload are deployment concerns.
- SSO/SAML/OIDC federation and device-bound sessions.
- Per-tenant encryption keys and dedicated-database escape hatch.
- Distributed rate limiting across multiple API instances (current limiter is in-process).

These are documented follow-ups, not hidden gaps.
