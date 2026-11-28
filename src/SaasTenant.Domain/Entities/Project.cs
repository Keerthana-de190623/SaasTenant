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

    /// <summary>
    /// SQL Server rowversion used for optimistic concurrency. EF maps this as
    /// a database-generated 8-byte token; clients echo it in If-Match.
    /// </summary>
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public Tenant Tenant { get; set; } = default!;
}
