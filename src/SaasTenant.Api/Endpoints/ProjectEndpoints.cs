using SaasTenant.Api.Auth;
using SaasTenant.Api.Dtos;
using SaasTenant.Api.Validation;
using SaasTenant.Domain.Enums;
using SaasTenant.Domain.Interfaces;
using SaasTenant.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace SaasTenant.Api.Endpoints;

public static class ProjectEndpoints
{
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
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return Results.Ok(new PagedResult<ProjectDto>(
            projects.Select(ProjectMapper.ToDto).ToList(),
            page,
            pageSize,
            totalCount));
    }

    private static async Task<IResult> GetById(Guid id, AppDbContext db, CancellationToken ct)
    {
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id, ct);
        return project is null
            ? Results.NotFound()
            : Results.Ok(ProjectMapper.ToDto(project));
    }

    private static async Task<IResult> Create(
        CreateProjectRequest request,
        AppDbContext db,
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
        await db.SaveChangesAsync(ct);

        return Results.Created($"/api/projects/{project.Id}", ProjectMapper.ToDto(project));
    }

    private static async Task<IResult> Update(
        Guid id,
        UpdateProjectRequest request,
        AppDbContext db,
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

        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null)
            return Results.NotFound();

        project.Name = request.Name.Trim();
        project.Description = request.Description;
        project.Status = status;
        project.UpdatedAtUtc = DateTimeOffset.UtcNow;

        await db.SaveChangesAsync(ct);
        return Results.Ok(ProjectMapper.ToDto(project));
    }

    private static async Task<IResult> Delete(Guid id, AppDbContext db, CancellationToken ct)
    {
        var project = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, ct);
        if (project is null)
            return Results.NotFound();

        db.Projects.Remove(project);
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }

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
