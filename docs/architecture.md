# Architecture

## Tenancy model

**Shared database, shared schema, row-level isolation via `TenantId`.**

This is the standard cost-efficient SaaS model for an MVP: one database, one set of tables, and every tenant-scoped row carries a `TenantId`. Alternatives (database-per-tenant or schema-per-tenant) give stronger isolation but multiply migration and operational cost; they can be layered on later without changing the domain model.

## Data model

```
Tenant (1) ──< (N) ApplicationUser
Tenant (1) ──< (N) Project
Tenant (1) ──< (N) RefreshToken
Tenant (1) ──< (N) AuditLog

Tenant:       Id, Name, Slug (unique), IsActive, CreatedAtUtc
User:         Id, TenantId, Email, NormalizedEmail (globally unique),
              PasswordHash, DisplayName, IsTenantAdmin, CreatedAtUtc
Project:      Id, TenantId, Name, Description, Status,
              CreatedAtUtc, UpdatedAtUtc, RowVersion
              [unique: TenantId + Name]
RefreshToken: Id, TenantId, UserId, TokenHash (unique), FamilyId,
              CreatedAtUtc, ExpiresAtUtc, RevokedAtUtc,
              ReplacedByTokenId, CreatedByIp
AuditLog:     Id, TenantId, ActorUserId, ActorEmail, Action,
              EntityType, EntityId, CorrelationId, IpAddress, CreatedAtUtc
```

`ApplicationUser`, `Project`, `RefreshToken` and `AuditLog` implement `ITenantScoped`. `Tenant` itself is not tenant-filtered because registration must create it before a tenant context exists.

Email is globally unique for the MVP. This makes login simple (email → user → tenant) and avoids a custom Identity user store. If users must belong to multiple tenants or reuse an email across tenants, change the unique index to `(TenantId, NormalizedEmail)` and add a tenant-selection step to login.

## Isolation enforcement

### 1. Tenant context

`ITenantContext` is a scoped service holding `CurrentTenantId`. `TenantResolutionMiddleware` sets it from the `tenant_id` claim of the validated JWT. `Guid.Empty` means "no tenant", which fails closed.

### 2. Query filters

In `AppDbContext.OnModelCreating`:

```csharp
modelBuilder.Entity<Project>().HasQueryFilter(p => p.TenantId == _tenant.CurrentTenantId);
modelBuilder.Entity<ApplicationUser>().HasQueryFilter(u => u.TenantId == _tenant.CurrentTenantId);
modelBuilder.Entity<RefreshToken>().HasQueryFilter(t => t.TenantId == _tenant.CurrentTenantId);
modelBuilder.Entity<AuditLog>().HasQueryFilter(a => a.TenantId == _tenant.CurrentTenantId);
```

The filter value comes from the scoped context instance, so it is resolved per request. Cross-tenant queries are possible only via explicit `IgnoreQueryFilters()`, which is used deliberately in login/registration uniqueness checks.

### 3. Write interceptor

`TenantSaveChangesInterceptor` runs on every `SaveChanges`/`SaveChangesAsync`:

- `Added` tenant-scoped entities with `TenantId == Guid.Empty` get the ambient tenant id.
- `Added` entities with a different `TenantId` are rejected.
- `Modified`/`Deleted` entities with a different `TenantId` are rejected.

This means a forged `tenantId` in a request body cannot create or mutate another tenant's data.

### 4. No tenant id in routes

Endpoints are `/api/projects` rather than `/api/tenants/{tenantId}/projects`. There is no client-supplied tenant id to tamper with.

## Registration transaction

Registration is the one anonymous flow that writes tenant-scoped data:

1. Begin an EF execution-strategy transaction (SQL Server retrying strategy requires this).
2. Insert `Tenant`.
3. Set the scoped tenant context to the new tenant id.
4. Insert the admin `ApplicationUser` and its hashed `RefreshToken`.
5. Commit; issue a JWT and set the refresh cookie.

If any step fails, neither the tenant nor the user is persisted.

## Authentication

- Passwords are hashed with PBKDF2 via `IPasswordHasher<T>` from Identity core (no Identity EF store).
- JWT is HMAC-SHA256, issuer/audience/lifetime validated, with a stable `kid` for key lookup.
- Claims: `sub`, `tenant_id`, `email`, `name`, `role`, `jti`.
- Roles: `TenantAdmin` (created at registration) and `Member`. The named policy `TenantAdminOnly` is applied to `DELETE /api/projects/{id}` and `GET /api/audit`; other project endpoints require only an authenticated tenant member. The dashboard hides admin-only actions, but enforcement lives on the server.
- Access token lifetime: 60 minutes. The access token is held in memory by the browser; the refresh token lives in an httpOnly, `SameSite=Strict` cookie scoped to `/api/auth`.

### Refresh rotation

Only the SHA-256 hash of a refresh token is stored. Each token belongs to a `FamilyId`:

1. `/api/auth/refresh` requires the cookie plus a custom `X-Requested-With` header (CSRF defence).
2. The active token is conditionally marked revoked in a transaction and a successor is issued.
3. If a revoked token is replayed, reuse is assumed and the entire family is revoked.
4. `/api/auth/logout` revokes the whole family so stolen successors also die.

Because refresh/logout have no JWT, the service looks up tokens with `IgnoreQueryFilters()` and then sets the ambient tenant from the stored token before any write, so the write interceptor still validates the tenant.

### Optimistic concurrency and audit

`Projects.RowVersion` is a SQL Server `rowversion`. All `GET` responses include it as `rowVersion` and an `ETag`; `PUT`/`DELETE` require a matching quoted `If-Match`, set it as the EF original value, and translate `DbUpdateConcurrencyException` into `409`.

`IAuditService.Record()` adds an `AuditLog` row to the same change tracker as the project mutation, so the event and the data commit in one transaction. The tenant comes from `ITenantContext`; actor, correlation id and IP come from `IHttpContextAccessor`.

## Error handling

`AddProblemDetails()` + `UseExceptionHandler()` produce RFC 7807 responses. Validation uses DataAnnotations and returns `Results.ValidationProblem`. Cross-tenant lookups intentionally return `404`; stale writes return `409`.

## Testing strategy

Integration tests boot the real API via `WebApplicationFactory<Program>` and point it at SQL Server LocalDB database `SaasTenant_Tests` through `appsettings.Testing.json`. EF InMemory and SQLite are deliberately avoided so query filters, indexes, and transaction behaviour match production.
