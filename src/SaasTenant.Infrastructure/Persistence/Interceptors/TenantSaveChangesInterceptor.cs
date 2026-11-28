using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SaasTenant.Domain.Interfaces;

namespace SaasTenant.Infrastructure.Persistence.Interceptors;

/// <summary>
/// Last line of defence for writes: stamps new tenant-scoped entities with the
/// ambient tenant id and rejects any entity that belongs to a different tenant.
/// </summary>
public sealed class TenantSaveChangesInterceptor : SaveChangesInterceptor
{
    private readonly ITenantContext _tenant;

    public TenantSaveChangesInterceptor(ITenantContext tenant) => _tenant = tenant;

    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData,
        InterceptionResult<int> result)
    {
        Apply(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Apply(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void Apply(DbContext? context)
    {
        if (context is null)
            return;

        var entries = context.ChangeTracker.Entries<ITenantScoped>().ToList();
        if (entries.Count == 0)
            return;

        var tenantId = _tenant.CurrentTenantId;
        if (tenantId == Guid.Empty)
            throw new InvalidOperationException("A tenant context is required for tenant-scoped writes.");

        foreach (var entry in entries)
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    if (entry.Entity.TenantId == Guid.Empty)
                        entry.Entity.TenantId = tenantId;
                    else if (entry.Entity.TenantId != tenantId)
                        throw new InvalidOperationException(
                            "Cross-tenant write blocked: the entity TenantId does not match the current tenant.");
                    break;

                case EntityState.Modified:
                case EntityState.Deleted:
                    if (entry.Entity.TenantId != tenantId)
                        throw new InvalidOperationException(
                            "Cross-tenant write blocked: the entity TenantId does not match the current tenant.");
                    break;
            }
        }
    }
}
