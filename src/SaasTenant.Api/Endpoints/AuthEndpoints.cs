using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SaasTenant.Api.Auth;
using SaasTenant.Api.Dtos;
using SaasTenant.Api.Validation;
using SaasTenant.Domain.Entities;
using SaasTenant.Domain.Interfaces;
using SaasTenant.Infrastructure.Persistence;

namespace SaasTenant.Api.Endpoints;

public static class AuthEndpoints
{
    public static RouteGroupBuilder MapAuthEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/auth")
            .WithTags("Auth")
            .RequireRateLimiting("api");

        group.MapPost("/register", Register)
            .AllowAnonymous()
            .RequireRateLimiting("auth")
            .WithName("RegisterTenant");

        group.MapPost("/login", Login)
            .AllowAnonymous()
            .RequireRateLimiting("auth")
            .WithName("Login");

        group.MapGet("/me", Me)
            .RequireAuthorization()
            .WithName("GetCurrentUser");

        return group;
    }

    private static async Task<IResult> Register(
        RegisterRequest request,
        AppDbContext db,
        ITenantContext tenantContext,
        IPasswordService passwords,
        ITokenService tokens,
        CancellationToken ct)
    {
        var validationErrors = RequestValidation.Validate(request);
        if (validationErrors is not null)
            return Results.ValidationProblem(validationErrors);

        var email = request.Email.Trim();
        var normalizedEmail = email.ToUpperInvariant();
        var slug = request.Slug.Trim().ToLowerInvariant();

        // SQL Server uses a retrying execution strategy, so the manual
        // transaction must be executed through that strategy.
        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            // A retry must start from a clean change tracker and tenant scope.
            db.ChangeTracker.Clear();
            tenantContext.Clear();

            if (await db.Tenants.AnyAsync(t => t.Slug == slug, ct))
                return Results.Conflict(new ProblemDetails
                {
                    Title = "Tenant slug is already in use",
                    Status = StatusCodes.Status409Conflict
                });

            if (await db.Users.IgnoreQueryFilters().AnyAsync(u => u.NormalizedEmail == normalizedEmail, ct))
                return Results.Conflict(new ProblemDetails
                {
                    Title = "Email is already registered",
                    Status = StatusCodes.Status409Conflict
                });

            await using var transaction = await db.Database.BeginTransactionAsync(ct);

            try
            {
                var tenant = new Tenant
                {
                    Id = Guid.NewGuid(),
                    Name = request.TenantName.Trim(),
                    Slug = slug
                };
                db.Tenants.Add(tenant);
                await db.SaveChangesAsync(ct);

                // Elevate the request scope to the newly created tenant so the filtered
                // user insert and the interceptor both see the right tenant id.
                tenantContext.SetTenant(tenant.Id);

                var user = new ApplicationUser
                {
                    Id = Guid.NewGuid(),
                    TenantId = tenant.Id,
                    Email = email,
                    NormalizedEmail = normalizedEmail,
                    PasswordHash = passwords.Hash(request.Password),
                    DisplayName = string.IsNullOrWhiteSpace(request.DisplayName)
                        ? email.Split('@')[0]
                        : request.DisplayName.Trim(),
                    IsTenantAdmin = true
                };
                db.Users.Add(user);
                await db.SaveChangesAsync(ct);
                await transaction.CommitAsync(ct);

                var (token, expiresAt) = tokens.Create(user, tenant);
                return Results.Created("/api/auth/me", new AuthResponse(
                    token,
                    expiresAt,
                    new TenantDto(tenant.Id, tenant.Name, tenant.Slug),
                    new UserDto(user.Id, user.TenantId, user.Email, user.DisplayName, user.IsTenantAdmin)));
            }
            catch (DbUpdateException ex) when (IsUniqueViolation(ex))
            {
                // Two requests can pass the checks above concurrently; the unique
                // indexes are the final arbiter. Translate their violation into a
                // clean 409 instead of an unhandled 500.
                await transaction.RollbackAsync(ct);
                return Results.Conflict(new ProblemDetails
                {
                    Title = "Tenant slug or email is already in use",
                    Status = StatusCodes.Status409Conflict
                });
            }
        });
    }

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException sql &&
        (sql.Number == 2601 || sql.Number == 2627);

    private static async Task<IResult> Login(
        LoginRequest request,
        AppDbContext db,
        ITenantContext tenantContext,
        IPasswordService passwords,
        ITokenService tokens,
        CancellationToken ct)
    {
        var validationErrors = RequestValidation.Validate(request);
        if (validationErrors is not null)
            return Results.ValidationProblem(validationErrors);

        var normalizedEmail = request.Email.Trim().ToUpperInvariant();

        // Login is intentionally cross-tenant: email is globally unique and the
        // tenant is not known until after the user is found.
        var user = await db.Users.IgnoreQueryFilters()
            .SingleOrDefaultAsync(u => u.NormalizedEmail == normalizedEmail, ct);

        if (user is null || !passwords.Verify(user.PasswordHash, request.Password))
            return Results.Unauthorized();

        var tenant = await db.Tenants
            .FirstOrDefaultAsync(t => t.Id == user.TenantId && t.IsActive, ct);

        if (tenant is null)
            return Results.Forbid();

        tenantContext.SetTenant(user.TenantId);
        var (token, expiresAt) = tokens.Create(user, tenant);

        return Results.Ok(new AuthResponse(
            token,
            expiresAt,
            new TenantDto(tenant.Id, tenant.Name, tenant.Slug),
            new UserDto(user.Id, user.TenantId, user.Email, user.DisplayName, user.IsTenantAdmin)));
    }

    private static async Task<IResult> Me(
        HttpContext http,
        AppDbContext db,
        CancellationToken ct)
    {
        var subject = http.User.FindFirst("sub")?.Value;
        if (!Guid.TryParse(subject, out var userId))
            return Results.Unauthorized();

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
            return Results.NotFound();

        var tenant = await db.Tenants.FirstOrDefaultAsync(t => t.Id == user.TenantId, ct);
        if (tenant is null)
            return Results.NotFound();

        return Results.Ok(new CurrentUserResponse(
            new UserDto(user.Id, user.TenantId, user.Email, user.DisplayName, user.IsTenantAdmin),
            new TenantDto(tenant.Id, tenant.Name, tenant.Slug)));
    }
}
