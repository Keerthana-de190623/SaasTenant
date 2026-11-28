using System.ComponentModel.DataAnnotations;

namespace SaasTenant.Api.Dtos;

public sealed record RegisterRequest(
    [property: Required, StringLength(200, MinimumLength = 2)] string TenantName,
    [property: Required, RegularExpression("^[a-z0-9]+(?:-[a-z0-9]+)*$")] string Slug,
    [property: Required, EmailAddress, StringLength(256)] string Email,
    [property: Required, MinLength(8), StringLength(128)] string Password,
    [property: StringLength(200)] string? DisplayName);

public sealed record LoginRequest(
    [property: Required, EmailAddress, StringLength(256)] string Email,
    [property: Required] string Password);

public sealed record TenantDto(Guid Id, string Name, string Slug);

public sealed record UserDto(Guid Id, Guid TenantId, string Email, string DisplayName, bool IsTenantAdmin);

public sealed record AuthResponse(
    string AccessToken,
    DateTimeOffset ExpiresAt,
    TenantDto Tenant,
    UserDto User);

public sealed record CurrentUserResponse(UserDto User, TenantDto Tenant);
