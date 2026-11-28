using SaasTenant.Domain.Entities;

namespace SaasTenant.Api.Auth;

public interface ITokenService
{
    (string Token, DateTimeOffset ExpiresAt) Create(ApplicationUser user, Tenant tenant);
}
