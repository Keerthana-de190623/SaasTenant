using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SaasTenant.Api.Auth;
using SaasTenant.Api.Dtos;
using SaasTenant.Infrastructure.Persistence;

namespace SaasTenant.Api.Endpoints;

public static class AuditEndpoints
{
    public static RouteGroupBuilder MapAuditEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/audit")
            .RequireAuthorization(Policies.TenantAdminOnly)
            .RequireRateLimiting("api")
            .WithTags("Audit");

        group.MapGet("/", List).WithName("ListAuditLogs");
        return group;
    }

    private static async Task<IResult> List(
        AppDbContext db,
        int page = 1,
        int pageSize = 50,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = db.AuditLogs.AsNoTracking()
            .OrderByDescending(a => a.CreatedAtUtc)
            .ThenByDescending(a => a.Id);

        var totalCount = await query.CountAsync(ct);
        var entries = await query
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        var items = entries.Select(a => new AuditLogDto(
            a.Id,
            a.ActorUserId,
            a.ActorEmail,
            a.Action,
            a.EntityType,
            a.EntityId,
            a.CorrelationId,
            a.IpAddress,
            a.CreatedAtUtc)).ToList();

        return Results.Ok(new PagedResult<AuditLogDto>(items, page, pageSize, totalCount));
    }
}
