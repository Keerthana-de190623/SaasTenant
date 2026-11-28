namespace SaasTenant.Api.Options;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";
    public const string SigningKeyId = "saastenant-v1";

    public string Issuer { get; set; } = "SaasTenant";
    public string Audience { get; set; } = "SaasTenant.Web";
    public string SigningKey { get; set; } = string.Empty;
    public int AccessTokenMinutes { get; set; } = 60;
}
