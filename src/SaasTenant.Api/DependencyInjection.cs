using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using SaasTenant.Api.Audit;
using SaasTenant.Api.Auth;
using SaasTenant.Api.Endpoints;
using SaasTenant.Api.Middleware;
using SaasTenant.Api.Options;

namespace SaasTenant.Api;

public static class DependencyInjection
{
    public static IServiceCollection AddApiServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // Handles malformed JSON in the real Kestrel pipeline before the
        // generic exception handler can turn it into a 500.
        services.AddExceptionHandler<BadRequestExceptionHandler>();
        services.AddProblemDetails();
        services.AddOpenApi();

        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));
        services.Configure<FirewallOptions>(configuration.GetSection(FirewallOptions.SectionName));
        services.Configure<RefreshTokenOptions>(configuration.GetSection(RefreshTokenOptions.SectionName));

        services.AddHttpContextAccessor();

        // The dashboard's security page runs probes through the real HTTP
        // pipeline. Point this at the API's HTTP port for local development.
        services.AddHttpClient(SecurityEndpoints.SelfClientName, client =>
        {
            var baseUrl = configuration["SecuritySimulation:BaseUrl"] ?? "http://localhost:5135";
            client.BaseAddress = new Uri(baseUrl);
            client.Timeout = TimeSpan.FromSeconds(60);
        });

        services.AddScoped<IPasswordService, PasswordService>();
        services.AddScoped<ITokenService, TokenService>();
        services.AddScoped<IRefreshTokenService, RefreshTokenService>();
        services.AddScoped<IAuditService, AuditService>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();

        // Bind through IOptions so the final configuration (including test/dev
        // overrides applied after Program starts) is used for validation.
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((options, jwtOptions) =>
            {
                var jwt = jwtOptions.Value;
                if (string.IsNullOrWhiteSpace(jwt.SigningKey))
                    throw new InvalidOperationException("Jwt:SigningKey is not configured.");

                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey))
                    {
                        KeyId = JwtOptions.SigningKeyId
                    },
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.Zero,
                    NameClaimType = "sub",
                    RoleClaimType = Claims.Role
                };
            });
        services.AddAuthorizationBuilder()
            .AddPolicy(Policies.TenantAdminOnly, policy => policy.RequireRole("TenantAdmin"));

        var origins = configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
            ?? new[] { "http://localhost:5173" };
        services.AddCors(options =>
            options.AddPolicy("Web", policy => policy
                .WithOrigins(origins)
                .AllowAnyHeader()
                .AllowAnyMethod()
                .AllowCredentials()));

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, token) =>
            {
                context.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                await Results.Problem(
                    title: "Too many requests",
                    detail: "Slow down and retry shortly.",
                    statusCode: StatusCodes.Status429TooManyRequests,
                    type: "https://tools.ietf.org/html/rfc9110#section-15.5.15")
                    .ExecuteAsync(context.HttpContext);
            };

            options.AddFixedWindowLimiter("auth", limiter =>
            {
                limiter.PermitLimit = 100;
                limiter.Window = TimeSpan.FromMinutes(1);
                limiter.QueueLimit = 0;
            });

            // Broad per-client ceiling for all authenticated API traffic.
            options.AddPolicy("api", context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 300,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));
        });

        return services;
    }
}
