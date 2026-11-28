using Microsoft.EntityFrameworkCore;
using SaasTenant.Domain.Entities;
using SaasTenant.Domain.Interfaces;

namespace SaasTenant.Infrastructure.Persistence;

public sealed class AppDbContext : DbContext
{
    private readonly ITenantContext _tenant;

    public AppDbContext(DbContextOptions<AppDbContext> options, ITenantContext tenant)
        : base(options) => _tenant = tenant;

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<ApplicationUser> Users => Set<ApplicationUser>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        // The tenant id is read from the scoped ITenantContext at query time.
        // Tenant itself is deliberately not filtered (registration needs it).
        modelBuilder.Entity<Project>()
            .HasQueryFilter(p => p.TenantId == _tenant.CurrentTenantId);
        modelBuilder.Entity<ApplicationUser>()
            .HasQueryFilter(u => u.TenantId == _tenant.CurrentTenantId);
        modelBuilder.Entity<RefreshToken>()
            .HasQueryFilter(t => t.TenantId == _tenant.CurrentTenantId);
        modelBuilder.Entity<AuditLog>()
            .HasQueryFilter(a => a.TenantId == _tenant.CurrentTenantId);
    }
}
