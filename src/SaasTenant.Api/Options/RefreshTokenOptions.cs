namespace SaasTenant.Api.Options;

public sealed class RefreshTokenOptions
{
    public const string SectionName = "RefreshTokens";

    public string CookieName { get; set; } = "saastenant.refresh";
    public string CookiePath { get; set; } = "/api/auth";
    public int Days { get; set; } = 14;
    public bool ForceSecureCookie { get; set; }
    public string CsrfHeaderName { get; set; } = "X-Requested-With";
    public string CsrfHeaderValue { get; set; } = "SaasTenant.Web";
}
