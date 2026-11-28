using System.ComponentModel.DataAnnotations;
using SaasTenant.Domain.Entities;

namespace SaasTenant.Api.Dtos;

public sealed record CreateProjectRequest(
    [property: Required, StringLength(200, MinimumLength = 2)] string Name,
    [property: StringLength(2000)] string? Description,
    string? Status);

public sealed record UpdateProjectRequest(
    [property: Required, StringLength(200, MinimumLength = 2)] string Name,
    [property: StringLength(2000)] string? Description,
    string? Status);

public sealed record ProjectDto(
    Guid Id,
    Guid TenantId,
    string Name,
    string? Description,
    string Status,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? UpdatedAtUtc);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount);

public static class ProjectMapper
{
    public static ProjectDto ToDto(Project project) => new(
        project.Id,
        project.TenantId,
        project.Name,
        project.Description,
        project.Status.ToString(),
        project.CreatedAtUtc,
        project.UpdatedAtUtc);
}
