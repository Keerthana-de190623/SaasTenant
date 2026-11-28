namespace SaasTenant.Domain.Interfaces;

/// <summary>
/// Ambient tenant identity for the current request/scope. Guid.Empty means no tenant
/// has been resolved and tenant-scoped operations must fail closed.
/// </summary>
public interface ITenantContext
{
    Guid CurrentTenantId { get; }

    void SetTenant(Guid tenantId);

    void Clear();
}
