using FluentAssertions;
using SaasTenant.Infrastructure.Tenancy;
using Xunit;

namespace SaasTenant.Infrastructure.Tests;

public sealed class TenantContextTests
{
    [Fact]
    public void Starts_With_An_Empty_Tenant_Id_And_Fails_Closed()
    {
        var context = new TenantContext();

        context.CurrentTenantId.Should().Be(Guid.Empty);
    }

    [Fact]
    public void SetTenant_And_Clear_Work_As_Expected()
    {
        var context = new TenantContext();
        var tenantId = Guid.NewGuid();

        context.SetTenant(tenantId);
        context.CurrentTenantId.Should().Be(tenantId);

        context.Clear();
        context.CurrentTenantId.Should().Be(Guid.Empty);
    }

    [Fact]
    public void SetTenant_Rejects_An_Empty_Id()
    {
        var context = new TenantContext();

        var act = () => context.SetTenant(Guid.Empty);

        act.Should().Throw<ArgumentException>();
    }
}
