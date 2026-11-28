using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using SaasTenant.Api.Auth;
using SaasTenant.Api.Dtos;

namespace SaasTenant.Api.Endpoints;

/// <summary>
/// Runs a fixed, read-only set of attack probes against the local API through
/// the real HTTP pipeline, then returns a report for the dashboard. It is
/// admin-only so anonymous users cannot consume the auth rate-limit budget.
/// </summary>
public static class SecurityEndpoints
{
    public const string SelfClientName = "SecuritySimulation";

    private static readonly string[] ExpectedHeaders =
    {
        "X-Content-Type-Options",
        "X-Frame-Options",
        "Content-Security-Policy",
        "Referrer-Policy"
    };

    public static RouteGroupBuilder MapSecurityEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/api/security")
            .RequireAuthorization(Policies.TenantAdminOnly)
            .RequireRateLimiting("api")
            .WithTags("Security");

        group.MapPost("/simulate", Simulate).WithName("RunSecuritySimulation");
        return group;
    }

    private static async Task<IResult> Simulate(
        HttpContext http,
        IHttpClientFactory httpClientFactory,
        CancellationToken ct)
    {
        var client = httpClientFactory.CreateClient(SelfClientName);
        var authorization = http.Request.Headers["Authorization"].ToString();
        var probes = new List<SecurityProbeResult>();

        // Use an authenticated tenant endpoint here. The auth limiter is intentionally
        // saturated by the final probe, so a malformed login would return 429 on a repeat run.
        var malformed = await SendAsync(client, HttpMethod.Post, "/api/projects", authorization,
            "{ this is not json", ct);
        Add(probes, "Malformed JSON body", malformed.Status, 400, malformed.Status == 400,
            "Invalid JSON on a tenant endpoint must produce ProblemDetails, not a 500.");

        var traversal = await SendAsync(client, HttpMethod.Get,
            "/api/projects/%2E%2E%2Fetc%2Fpasswd", authorization, null, ct);
        Add(probes, "Encoded path traversal", traversal.Status, 400, traversal.Status == 400,
            "Encoded dot segments are rejected before routing/database work.");

        var badMethod = await SendAsync(client, new HttpMethod("TRACE"), "/health", null, null, ct);
        Add(probes, "Unexpected HTTP method", badMethod.Status, 405, badMethod.Status == 405,
            "TRACE is outside the firewall's allowed method list.");

        var oversizedBody = "{\"name\":\"" + new string('A', 1_200_000) + "\"}";
        var oversized = await SendAsync(client, HttpMethod.Post, "/api/projects", authorization,
            oversizedBody, ct);
        Add(probes, "Oversized request body", oversized.Status, 413, oversized.Status == 413,
            "Content-Length above the configured 1 MB ceiling is rejected early.");

        const string forgedToken = "eyJhbGciOiJIUzI1NiJ9.eyJ0ZW5hbnRfaWQiOiJmYWtlIn0.fake";
        var forged = await SendAsync(client, HttpMethod.Get, "/api/projects",
            $"Bearer {forgedToken}", null, ct);
        Add(probes, "Forged JWT", forged.Status, 401, forged.Status == 401,
            "Invalid signature/lifetime is rejected by JWT validation.");

        const string sqlPayload = "' OR 1=1 --";
        var sql = await SendAsync(client, HttpMethod.Get,
            $"/api/projects?search={Uri.EscapeDataString(sqlPayload)}", authorization, null, ct);
        var sqlCount = ReadTotalCount(sql.Body);
        Add(probes, "SQL injection in search", sql.Status, 200,
            sql.Status == 200 && sqlCount == 0,
            sqlCount.HasValue
                ? $"Parameterised query returned totalCount = {sqlCount} (expected 0)."
                : "Response did not contain a totalCount.");

        const string xssPayload = "<script>alert(1)</script>";
        var xss = await SendAsync(client, HttpMethod.Get,
            $"/api/projects?search={Uri.EscapeDataString(xssPayload)}", authorization, null, ct);
        var rawScriptReturned = xss.Body.Contains("<script>", StringComparison.OrdinalIgnoreCase);
        Add(probes, "XSS payload in search", xss.Status, 200,
            xss.Status == 200 && !rawScriptReturned,
            rawScriptReturned
                ? "Raw <script> was present in the response."
                : "No raw script tag was reflected into JSON.");

        var health = await SendAsync(client, HttpMethod.Get, "/health", null, null, ct);
        var headersPresent = ExpectedHeaders.Count(header => health.Headers.Contains(header));
        Add(probes, "Security headers", health.Status, 200,
            health.Status == 200 && headersPresent == ExpectedHeaders.Length,
            $"{headersPresent}/{ExpectedHeaders.Length} expected headers present on /health.");

        const string badLogin = "{\"email\":\"nobody@example.test\",\"password\":\"Wrong12345!\"}";
        var rateLimited = 0;
        for (var i = 0; i < 105; i++)
        {
            using var content = new StringContent(badLogin, Encoding.UTF8, "application/json");
            using var response = await client.PostAsync("/api/auth/login", content, ct);
            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                rateLimited++;
        }
        Add(probes, "Auth rate-limit burst", rateLimited, 1, rateLimited > 0,
            $"{rateLimited} of 105 login attempts returned 429.",
            observedLabel: $"{rateLimited} × 429",
            expectedLabel: "≥1 × 429");

        return Results.Ok(new SecuritySimulationResult(probes, rateLimited, DateTimeOffset.UtcNow));
    }

    private static async Task<ProbeResponse> SendAsync(
        HttpClient client,
        HttpMethod method,
        string path,
        string? authorization,
        string? body,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, path);
        if (!string.IsNullOrWhiteSpace(authorization))
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        if (body is not null)
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");

        using var response = await client.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        return new ProbeResponse((int)response.StatusCode, text, response.Headers);
    }

    private static int? ReadTotalCount(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.TryGetProperty("totalCount", out var value)
                && value.TryGetInt32(out var count)
                    ? count
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void Add(
        List<SecurityProbeResult> probes,
        string name,
        int status,
        int expected,
        bool passed,
        string detail,
        string? observedLabel = null,
        string? expectedLabel = null) => probes.Add(new SecurityProbeResult(
            name,
            status,
            expected,
            passed,
            detail,
            observedLabel ?? status.ToString(),
            expectedLabel ?? expected.ToString()));

    private sealed record ProbeResponse(int Status, string Body, HttpResponseHeaders Headers);
}
