using SaasTenant.Domain.Interfaces;

namespace SaasTenant.Domain.Entities;

/// <summary>
/// A hashed, rotating session token. Only the SHA-256 hash is stored, so a
/// database read cannot be replayed as a cookie. FamilyId lets us revoke an
/// entire chain when reuse is detected.
/// </summary>
public sealed class RefreshToken : ITenantScoped
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid UserId { get; set; }
    public string TokenHash { get; set; } = default!;
    public Guid FamilyId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset ExpiresAtUtc { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
    public Guid? ReplacedByTokenId { get; set; }
    public string? CreatedByIp { get; set; }

    public ApplicationUser User { get; set; } = default!;
}
