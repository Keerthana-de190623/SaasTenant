using SaasTenant.Api;
using SaasTenant.Api.Endpoints;
using SaasTenant.Api.Middleware;
using SaasTenant.Infrastructure;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddApiServices(builder.Configuration);
builder.Services.AddInfrastructure(builder.Configuration);

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseRouting();
app.UseCors("Web");
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseMiddleware<TenantResolutionMiddleware>();

app.MapGet("/", () => Results.Ok(new { name = "SaasTenant API", docs = "/scalar" }))
    .AllowAnonymous();
app.MapGet("/health", () => Results.Ok(new { status = "Healthy" }))
    .AllowAnonymous();

app.MapAuthEndpoints();
app.MapProjectEndpoints();

app.MapOpenApi();
app.MapScalarApiReference();

app.Run();

// Exposed for WebApplicationFactory integration tests.
public partial class Program { }
