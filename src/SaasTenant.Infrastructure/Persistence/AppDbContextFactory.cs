using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using SaasTenant.Infrastructure.Tenancy;

namespace SaasTenant.Infrastructure.Persistence;

/// <summary>
/// Used only by `dotnet ef` so migrations can be created without booting the API.
/// </summary>
public sealed class AppDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    private const string LocalDbFallback =
        "Server=(localdb)\\MSSQLLocalDB;Database=SaasTenant;Trusted_Connection=True;TrustServerCertificate=True";

    public AppDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Default")
            ?? LocalDbFallback;

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(connectionString)
            .Options;

        var tenant = new TenantContext();
        tenant.SetTenant(Guid.NewGuid());
        return new AppDbContext(options, tenant);
    }
}
