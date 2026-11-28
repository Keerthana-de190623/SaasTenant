using Microsoft.AspNetCore.Authorization;
using SaasTenant.Api.Auth;
using SaasTenant.Domain.Interfaces;

namespace SaasTenant.Api.Middleware;

/// <summary>
/// Resolves the tenant from the validated JWT BEFORE the endpoint executes, so
/// EF Core query filters and the SaveChanges interceptor see the correct scope.
/// Anonymous endpoints (register/login/health) are intentionally skipped.
/// </summary>
public sealed class TenantResolutionMiddleware
{
    private readonly RequestDelegate _next;

    public TenantResolutionMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context, ITenantContext tenant)
    {
        var endpoint = context.GetEndpoint();
        var isAnonymous = endpoint?.Metadata.GetMetadata<IAllowAnonymous>() is not null;

        if (context.User.Identity?.IsAuthenticated == true)
        {
            var rawTenantId = context.User.FindFirst(Claims.TenantId)?.Value;

            if (Guid.TryParse(rawTenantId, out var tenantId) && tenantId != Guid.Empty)
            {
                tenant.SetTenant(tenantId);
            }
            else if (!isAnonymous)
            {
                await Results.Problem(
                    title: "Tenant context missing",
                    statusCode: StatusCodes.Status403Forbidden,
                    detail: "The access token does not contain a valid tenant_id claim.")
                    .ExecuteAsync(context);
                return;
            }
        }

        await _next(context);
    }
}
