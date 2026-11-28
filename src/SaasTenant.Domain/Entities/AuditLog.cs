using SaasTenant.Domain.Interfaces;

namespace SaasTenant.Domain.Entities;

/// <summary>
/// Tenant-scoped audit trail entry. Written in the same transaction as the
/// business change so the event and the data cannot diverge.
/// </summary>
public sealed class AuditLog : ITenantScoped
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid ActorUserId { get; set; }
    public string ActorEmail { get; set; } = default!;
    public string Action { get; set; } = default!;
    public string EntityType { get; set; } = default!;
    public string EntityId { get; set; } = default!;
    public string? CorrelationId { get; set; }
    public string? IpAddress { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
