using Microsoft.AspNetCore.Http;
using SaasTenant.Api.Options;

namespace SaasTenant.Api.Auth;

/// <summary>
/// Refresh tokens live in an httpOnly cookie so JavaScript cannot read them.
/// SameSite=Strict plus a custom request header gives CSRF protection for the
/// two cookie-authenticated endpoints.
/// </summary>
public static class RefreshTokenCookie
{
    public static string Read(HttpRequest request, RefreshTokenOptions options) =>
        request.Cookies[options.CookieName] ?? string.Empty;

    public static bool HasCsrfHeader(HttpRequest request, RefreshTokenOptions options) =>
        string.Equals(
            request.Headers[options.CsrfHeaderName].ToString(),
            options.CsrfHeaderValue,
            StringComparison.Ordinal);

    public static void Append(
        HttpResponse response,
        HttpRequest request,
        RefreshTokenOptions options,
        string token,
        DateTimeOffset expiresAt)
    {
        response.Cookies.Append(options.CookieName, token, BuildOptions(request, options, expiresAt));
    }

    public static void Delete(HttpResponse response, HttpRequest request, RefreshTokenOptions options)
    {
        response.Cookies.Delete(options.CookieName, BuildOptions(request, options, null));
    }

    private static CookieOptions BuildOptions(
        HttpRequest request,
        RefreshTokenOptions options,
        DateTimeOffset? expiresAt) => new()
    {
        HttpOnly = true,
        // Vite proxies local dev to the API's HTTPS port, but the browser still
        // loads the page over plain HTTP. Keep loopback cookies non-Secure
        // unless explicitly forced; production should set ForceSecureCookie.
        Secure = options.ForceSecureCookie || (request.IsHttps && !IsLoopback(request)),
        SameSite = SameSiteMode.Strict,
        Path = options.CookiePath,
        Expires = expiresAt,
        IsEssential = true
    };

    private static bool IsLoopback(HttpRequest request)
    {
        var host = request.Host.Host;
        return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "127.0.0.1", StringComparison.Ordinal)
            || string.Equals(host, "::1", StringComparison.Ordinal);
    }
}
