using SaasTenant.Domain.Enums;
using SaasTenant.Domain.Interfaces;

namespace SaasTenant.Domain.Entities;

public sealed class Project : ITenantScoped
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public string Name { get; set; } = default!;
    public string? Description { get; set; }
    public ProjectStatus Status { get; set; } = ProjectStatus.Active;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? UpdatedAtUtc { get; set; }

    public Tenant Tenant { get; set; } = default!;
}
