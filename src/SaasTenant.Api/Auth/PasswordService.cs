using Microsoft.AspNetCore.Identity;
using SaasTenant.Domain.Entities;

namespace SaasTenant.Api.Auth;

/// <summary>
/// PBKDF2 hashing via ASP.NET Core Identity's hasher, without pulling in
/// Identity's user store or its globally-unique normalized username constraint.
/// </summary>
public sealed class PasswordService : IPasswordService
{
    private readonly IPasswordHasher<ApplicationUser> _hasher = new PasswordHasher<ApplicationUser>();

    public string Hash(string password) => _hasher.HashPassword(new ApplicationUser(), password);

    public bool Verify(string hash, string password) =>
        _hasher.VerifyHashedPassword(new ApplicationUser(), hash, password) != PasswordVerificationResult.Failed;
}
