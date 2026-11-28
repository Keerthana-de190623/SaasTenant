using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SaasTenant.Api.Audit;
using SaasTenant.Api.Auth;
using SaasTenant.Api.Dtos;
using SaasTenant.Api.Validation;
using SaasTenant.Domain.Enums;
using SaasTenant.Domain.Interfaces;
using SaasTenant.Infrastructure.Persistence;

namespace SaasTenant.Api.Endpoints;

public static class ProjectEndpoints
{
    private const string EntityType = "Project";

    public static RouteGroupBuilder MapProjectEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/projects")
            .RequireAuthorization()
            .RequireRateLimiting("api")
            .WithTags("Projects");

        group.MapGet("/", List).WithName("ListProjects");
        group.MapGet("/{id:guid}", GetById).WithName("GetProject");
        group.MapPost("/", Create).WithName("CreateProject");
        group.MapPut("/{id:guid}", Update).WithName("UpdateProject");
        // Any tenant member can collaborate on projects; deleting is an
        // admin-only operation enforced by the named policy.
        group.MapDelete("/{id:guid}", Delete)
            .RequireAuthorization(Policies.TenantAdminOnly)
            .WithName("DeleteProject");

        return group;
    }

    private static async Task<IResult> List(
        AppDbContext db,
        int page = 1,
        int pageSize = 20,
        string? search = null,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = db.Projects.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search))
            query = query.Where(p => p.Name.Contains(search));

        var totalCount = await query.CountAsync(ct);
        var projects = await query
            .OrderByDescending(p => p.CreatedAtUtc)
            .ThenByDescending(p => p.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return Results.Ok(new PagedResult<ProjectDto>(
            projects.Select(ProjectMapper.ToDto).ToList(),
            page,
            pageSize,
            totalCount));
    }

    private static async Task<IResult> GetById(HttpContext http, Guid id, AppDbContext db, CancellationToken ct)
    {
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null)
            return Results.NotFound();

        var dto = ProjectMapper.ToDto(project);
        SetETag(http, dto);
        return Results.Ok(dto);
    }

    private static async Task<IResult> Create(
        HttpContext http,
        CreateProjectRequest request,
        AppDbContext db,
        IAuditService audit,
        ITenantContext tenantContext,
        CancellationToken ct)
    {
        var validationErrors = RequestValidation.Validate(request);
        if (validationErrors is not null)
            return Results.ValidationProblem(validationErrors);

        if (!TryParseStatus(request.Status, out var status))
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["Status"] = new[] { "Status must be Active, OnHold, Completed or Archived." }
            });

        var project = new Domain.Entities.Project
        {
            Id = Guid.NewGuid(),
            TenantId = tenantContext.CurrentTenantId,
            Name = request.Name.Trim(),
            Description = request.Description,
            Status = status
        };

        db.Projects.Add(project);
        audit.Record(AuditActions.ProjectCreated, EntityType, project.Id.ToString());
        await db.SaveChangesAsync(ct);

        var dto = ProjectMapper.ToDto(project);
        SetETag(http, dto);
        return Results.Created($"/api/projects/{project.Id}", dto);
    }

    private static async Task<IResult> Update(
        HttpContext http,
        Guid id,
        UpdateProjectRequest request,
        AppDbContext db,
        IAuditService audit,
        CancellationToken ct)
    {
        var validationErrors = RequestValidation.Validate(request);
        if (validationErrors is not null)
            return Results.ValidationProblem(validationErrors);

        if (!TryParseStatus(request.Status, out var status))
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["Status"] = new[] { "Status must be Active, OnHold, Completed or Archived." }
            });

        if (!TryParseIfMatch(http.Request.Headers["If-Match"].ToString(), out var expectedVersion))
            return InvalidIfMatch();

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null)
            return Results.NotFound();

        db.Entry(project).Property(p => p.RowVersion).OriginalValue = expectedVersion;

        project.Name = request.Name.Trim();
        project.Description = request.Description;
        project.Status = status;
        project.UpdatedAtUtc = DateTimeOffset.UtcNow;

        audit.Record(AuditActions.ProjectUpdated, EntityType, project.Id.ToString());

        if (!await TrySaveAsync(db, ct))
            return ConcurrencyConflict();

        var dto = ProjectMapper.ToDto(project);
        SetETag(http, dto);
        return Results.Ok(dto);
    }

    private static async Task<IResult> Delete(
        Guid id,
        HttpContext http,
        AppDbContext db,
        IAuditService audit,
        CancellationToken ct)
    {
        if (!TryParseIfMatch(http.Request.Headers["If-Match"].ToString(), out var expectedVersion))
            return InvalidIfMatch();

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null)
            return Results.NotFound();

        db.Entry(project).Property(p => p.RowVersion).OriginalValue = expectedVersion;
        db.Projects.Remove(project);
        audit.Record(AuditActions.ProjectDeleted, EntityType, project.Id.ToString());

        return await TrySaveAsync(db, ct)
            ? Results.NoContent()
            : ConcurrencyConflict();
    }

    private static async Task<bool> TrySaveAsync(AppDbContext db, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }
    }

    /// <summary>
    /// Accepts either a quoted ETag ("base64") or a raw base64 rowversion and
    /// requires the exact 8-byte SQL Server token.
    /// </summary>
    private static bool TryParseIfMatch(string? header, out byte[] rowVersion)
    {
        rowVersion = Array.Empty<byte>();
        var value = header?.Trim();
        if (string.IsNullOrWhiteSpace(value))
            return false;

        if (value.StartsWith("W/", StringComparison.OrdinalIgnoreCase))
            value = value[2..].Trim();

        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
            value = value[1..^1];

        try
        {
            rowVersion = Convert.FromBase64String(value);
            return rowVersion.Length == 8;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static IResult InvalidIfMatch() => Results.BadRequest(new ProblemDetails
    {
        Title = "If-Match required",
        Status = StatusCodes.Status400BadRequest,
        Detail = "Send the project's rowVersion from the last GET as a quoted If-Match header."
    });

    private static IResult ConcurrencyConflict() => Results.Conflict(new ProblemDetails
    {
        Title = "Concurrency conflict",
        Status = StatusCodes.Status409Conflict,
        Detail = "The project was changed by another user. Reload it and try again."
    });

    private static void SetETag(HttpContext http, ProjectDto dto) =>
        http.Response.Headers.ETag = $"\"{dto.RowVersion}\"";

    private static bool TryParseStatus(string? value, out ProjectStatus status)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            status = ProjectStatus.Active;
            return true;
        }

        return Enum.TryParse(value, ignoreCase: true, out status) && Enum.IsDefined(status);
    }
}
