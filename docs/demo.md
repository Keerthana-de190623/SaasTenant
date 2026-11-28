# Live multi-tenant demo

This demo shows two unrelated organizations using the **same API, same database, and same `Projects` table** while remaining logically isolated. The tenant is never taken from a URL or request body — it is derived from the signed JWT and pushed down into EF Core.

## Run it

From the repo root, with the API running on `http://localhost:5135` and Vite on `http://localhost:5173`:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\seed-demo.ps1
```

The script registers (or logs into) two tenants, seeds two projects in each, and prints an isolation proof. Open <http://localhost:5173> and sign in with either account.

| Tenant | Login | Password | Projects |
|---|---|---|---|
| Acme Analytics | `acme@saastenant.local` | `Acme12345!` | Q4 Revenue Dashboard, Customer Churn Model |
| Globex Logistics | `globex@saastenant.local` | `Globex12345!` | Fleet Route Optimizer, Warehouse Capacity Plan |

Use two browser profiles/windows to see both dashboards at the same time.

## What to demonstrate

1. **Sign in as Acme.** The header shows `Acme Analytics`; the list shows only Acme's two projects.
2. **Create a project.** It is stamped with Acme's tenant id by the `SaveChanges` interceptor — the client never sends a tenant id.
3. **Sign in as Globex in another window.** None of Acme's projects appear.
4. **Copy a Globex project id and request it with an Acme token.** The API returns `404`, not `403`, so resource existence is not leaked.
5. **Try an Acme token against Globex delete.** Also `404`; the authorization filter and query filter both fail closed.
6. **Role check.** Both demo users are `TenantAdmin`; members can be created in tests and can read/create/update but receive `403` on delete or audit access.
7. **Edit in two tabs.** Open the same project in two tabs; the second save returns `409` instead of silently overwriting the first (optimistic concurrency via `If-Match` + `rowVersion`).
8. **Sign out and back in.** Signing out revokes the refresh family server-side; the dashboard's refresh-on-401 path restores a session from the httpOnly cookie after a page reload.
9. **Open the Audit log.** Tenant admins see create/update/delete events for their workspace only, scoped by EF query filter and admin policy.

Expected script output includes:

```text
[TENANT A] Acme Analytics (acme-analytics)
  projects   : 2
    - Customer Churn Model
    - Q4 Revenue Dashboard

[TENANT B] Globex Logistics (globex-logistics)
  projects   : 2
    - Warehouse Capacity Plan
    - Fleet Route Optimizer

Isolation proof (same database, same tables, different JWT tenant_id):
  Acme token reads Globex project id  -> 404 (expect 404)
  Acme token deletes Globex project id -> 404 (expect 404)
  Anonymous list                       -> 401 (expect 401)
```

## Why this is competitive in 2026

The 2026 SaaS conversation has moved beyond "we have multi-tenancy" toward **provable isolation**, **server-side enforcement**, and **portability/vendor independence** — for example, recent AWS and research guidance on multi-tenant agentic systems pushes authorization below the application layer and into the runtime, while sovereignty reports put portability and open source at the centre of buyer decisions. SaasTenant is deliberately shaped around those expectations, at MVP scale.

| What buyers/engineers worry about in 2026 | Typical small SaaS starter | What SaasTenant demonstrates |
|---|---|---|
| Cross-tenant data leaks | One `where tenantId == ...` in each handler; easy to forget one | Four layers: JWT claim → scoped context → EF global query filter → `SaveChanges` interceptor |
| Tenant id trust | `?tenantId=` or `/tenants/{id}` in the URL, so users can guess ids | No tenant id in routes or bodies; it comes only from a validated signed token |
| Leaking existence | `403` tells an attacker a record exists | Cross-tenant reads return `404` |
| Broken writes | Client sends `tenantId`; server trusts it | Interceptor stamps and validates tenant on every write; fail-closed when context is empty |
| "Works on my machine" isolation tests | InMemory/SQLite, which cannot prove SQL Server filter/index behaviour | Integration tests run against real SQL Server LocalDB (`SaasTenant_Tests`) |
| Role creep | UI-only hiding | Named `TenantAdminOnly` policy on the server plus matching UI behaviour |
| Cheap attacks | No headers, no body limits, no filter | Request firewall, security headers, rate limiting, malformed-JSON `400`, oversized-body `413` |
| Stolen sessions | Long-lived token in localStorage, no revocation | Hash-only rotating refresh cookie, reuse detection, server logout, CSRF header |
| Lost updates | Last writer silently wins | `rowversion` + quoted `If-Match`; stale writes return `409` |
| Compliance questions | "Who changed it?" has no answer | Tenant-scoped audit rows committed in the same transaction as project writes |
| Vendor lock-in | Closed platform, opaque behaviour | Full source, plain SQL Server, documented setup, no proprietary runtime |
| Hiring signal | "I followed a tutorial" | Architecture story, failure-mode tests, migration history, CI, attack simulations |

## Honest limits

This is an MVP, not a hyperscaler platform. It intentionally does **not** yet include per-tenant databases, SSO/SAML, billing, blob storage isolation, soft delete, or a production WAF. The shared-database model is the cost-efficient default; the documented upgrade path for a high-compliance tenant is to move that tenant to a dedicated database without changing the domain model. Those tradeoffs are called out in `docs/architecture.md`.

## Further reading on the 2026 direction

- [AWS Prescriptive Guidance — Building multi-tenant architectures for agentic AI on AWS](https://docs.aws.amazon.com/pdfs/prescriptive-guidance/latest/agentic-ai-multitenant/agentic-ai-multitenant.pdf)
- [Securing the Agent: Vendor-Neutral, Multitenant Enterprise Retrieval and Tool Use](https://arxiv.org/html/2605.05287)
- [Sovereignty Is Control, Not Location — Futurum Group](https://futurumgroup.com/wp-content/uploads/2026/11/Sovereignty-Is-Control-Not-Location.pdf)
