namespace SaasTenant.Api.Auth;

/// <summary>
/// Named authorization policies used by minimal API endpoints.
/// </summary>
public static class Policies
{
    public const string TenantAdminOnly = "TenantAdminOnly";
}
