namespace SaasTenant.Domain.Interfaces;

public interface ITenantScoped
{
    Guid TenantId { get; set; }
}
