using SaasTenant.Domain.Interfaces;

namespace SaasTenant.Infrastructure.Tenancy;

public sealed class TenantContext : ITenantContext
{
    public Guid CurrentTenantId { get; private set; } = Guid.Empty;

    public void SetTenant(Guid tenantId)
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("A tenant id cannot be empty.", nameof(tenantId));

        CurrentTenantId = tenantId;
    }

    public void Clear() => CurrentTenantId = Guid.Empty;
}
