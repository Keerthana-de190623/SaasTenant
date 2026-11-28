using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SaasTenant.Api.Options;
using SaasTenant.Domain.Entities;
using SaasTenant.Domain.Interfaces;
using SaasTenant.Infrastructure.Persistence;
using RefreshTokenEntity = SaasTenant.Domain.Entities.RefreshToken;

namespace SaasTenant.Api.Auth;

public sealed record IssuedRefreshToken(string Token, DateTimeOffset ExpiresAt);

public sealed record RefreshResult(
    string Token,
    DateTimeOffset ExpiresAt,
    ApplicationUser User,
    Tenant Tenant);

public interface IRefreshTokenService
{
    Task<IssuedRefreshToken> IssueAsync(ApplicationUser user, string? ip, CancellationToken ct);

    /// <summary>
    /// Rotates a valid token. If an already-used token is presented again, the
    /// whole family is revoked and null is returned (reuse detection).
    /// </summary>
    Task<RefreshResult?> RotateAsync(string token, string? ip, CancellationToken ct);

    /// <summary>Revokes the entire family so logout also kills stolen successors.</summary>
    Task RevokeAsync(string token, CancellationToken ct);
}

public sealed class RefreshTokenService : IRefreshTokenService
{
    private readonly AppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly RefreshTokenOptions _options;

    public RefreshTokenService(
        AppDbContext db,
        ITenantContext tenant,
        IOptions<RefreshTokenOptions> options)
    {
        _db = db;
        _tenant = tenant;
        _options = options.Value;
    }

    public async Task<IssuedRefreshToken> IssueAsync(ApplicationUser user, string? ip, CancellationToken ct)
    {
        _tenant.SetTenant(user.TenantId);

        var rawToken = CreateToken();
        var entity = new RefreshTokenEntity
        {
            TenantId = user.TenantId,
            UserId = user.Id,
            TokenHash = Hash(rawToken),
            FamilyId = Guid.NewGuid(),
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddDays(_options.Days),
            CreatedByIp = TrimIp(ip)
        };

        _db.RefreshTokens.Add(entity);
        await _db.SaveChangesAsync(ct);
        return new IssuedRefreshToken(rawToken, entity.ExpiresAtUtc);
    }

    public async Task<RefreshResult?> RotateAsync(string token, string? ip, CancellationToken ct)
    {
        var hash = Hash(token);
        var strategy = _db.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await _db.Database.BeginTransactionAsync(ct);
            _db.ChangeTracker.Clear();

            var existing = await _db.RefreshTokens
                .IgnoreQueryFilters()
                .SingleOrDefaultAsync(t => t.TokenHash == hash, ct);

            if (existing is null)
                return null;

            // Anonymous refresh/logout have no JWT, so the service must set the
            // ambient tenant itself before any tenant-scoped write is saved.
            _tenant.SetTenant(existing.TenantId);
            var now = DateTimeOffset.UtcNow;

            if (existing.RevokedAtUtc is not null || existing.ExpiresAtUtc <= now)
            {
                await RevokeFamilyAsync(existing.FamilyId, now, ct);
                await transaction.CommitAsync(ct);
                return null;
            }

            var user = await _db.Users.IgnoreQueryFilters()
                .SingleOrDefaultAsync(u => u.Id == existing.UserId, ct);
            var tenant = await _db.Tenants
                .FirstOrDefaultAsync(t => t.Id == existing.TenantId && t.IsActive, ct);

            if (user is null || tenant is null)
            {
                await RevokeFamilyAsync(existing.FamilyId, now, ct);
                await transaction.CommitAsync(ct);
                return null;
            }

            var rawToken = CreateToken();
            var replacement = new RefreshTokenEntity
            {
                TenantId = existing.TenantId,
                UserId = existing.UserId,
                TokenHash = Hash(rawToken),
                FamilyId = existing.FamilyId,
                ExpiresAtUtc = now.AddDays(_options.Days),
                CreatedByIp = TrimIp(ip)
            };

            // Conditional update is the rotation lock: only one concurrent
            // request can claim an active token. Everyone else triggers reuse
            // detection and the family is revoked.
            var claimed = await _db.RefreshTokens
                .IgnoreQueryFilters()
                .Where(t => t.Id == existing.Id && t.RevokedAtUtc == null)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(t => t.RevokedAtUtc, now)
                        .SetProperty(t => t.ReplacedByTokenId, replacement.Id),
                    ct);

            if (claimed != 1)
            {
                await RevokeFamilyAsync(existing.FamilyId, now, ct);
                await transaction.CommitAsync(ct);
                return null;
            }

            _db.RefreshTokens.Add(replacement);
            await _db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            return new RefreshResult(rawToken, replacement.ExpiresAtUtc, user, tenant);
        });
    }

    public async Task RevokeAsync(string token, CancellationToken ct)
    {
        var hash = Hash(token);
        var existing = await _db.RefreshTokens
            .IgnoreQueryFilters()
            .SingleOrDefaultAsync(t => t.TokenHash == hash, ct);

        if (existing is null)
            return;

        _tenant.SetTenant(existing.TenantId);
        await RevokeFamilyAsync(existing.FamilyId, DateTimeOffset.UtcNow, ct);
    }

    private async Task RevokeFamilyAsync(Guid familyId, DateTimeOffset revokedAt, CancellationToken ct) =>
        await _db.RefreshTokens
            .IgnoreQueryFilters()
            .Where(t => t.FamilyId == familyId && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(t => t.RevokedAtUtc, revokedAt), ct);

    private static string CreateToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(32);
        return Convert.ToBase64String(bytes)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    private static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string? TrimIp(string? ip) =>
        string.IsNullOrWhiteSpace(ip) ? null : ip.Trim()[..Math.Min(ip.Trim().Length, 64)];
}
