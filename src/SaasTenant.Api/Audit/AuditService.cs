using Microsoft.AspNetCore.Http;
using SaasTenant.Api.Auth;
using SaasTenant.Domain.Entities;
using SaasTenant.Domain.Interfaces;
using SaasTenant.Infrastructure.Persistence;

namespace SaasTenant.Api.Audit;

public static class AuditActions
{
    public const string ProjectCreated = "Project.Created";
    public const string ProjectUpdated = "Project.Updated";
    public const string ProjectDeleted = "Project.Deleted";
}

public interface IAuditService
{
    /// <summary>
    /// Adds an audit row to the current change tracker. It is saved together
    /// with the business change by the endpoint's single SaveChanges call.
    /// </summary>
    void Record(string action, string entityType, string entityId);
}

public sealed class AuditService : IAuditService
{
    private const string CorrelationHeader = "X-Correlation-Id";

    private readonly AppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly IHttpContextAccessor _accessor;

    public AuditService(AppDbContext db, ITenantContext tenant, IHttpContextAccessor accessor)
    {
        _db = db;
        _tenant = tenant;
        _accessor = accessor;
    }

    public void Record(string action, string entityType, string entityId)
    {
        var tenantId = _tenant.CurrentTenantId;
        if (tenantId == Guid.Empty)
            throw new InvalidOperationException("A tenant context is required to write an audit log.");

        var http = _accessor.HttpContext;
        var actorId = Guid.TryParse(http?.User.FindFirst(Claims.Subject)?.Value, out var parsed)
            ? parsed
            : Guid.Empty;

        _db.AuditLogs.Add(new AuditLog
        {
            TenantId = tenantId,
            ActorUserId = actorId,
            ActorEmail = http?.User.FindFirst(Claims.Email)?.Value ?? "unknown",
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            CorrelationId = Limit(http?.Request.Headers[CorrelationHeader].ToString(), 100),
            IpAddress = Limit(http?.Connection.RemoteIpAddress?.ToString(), 64)
        });
    }

    private static string? Limit(string? value, int maxLength) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim()[..Math.Min(value.Trim().Length, maxLength)];
}
