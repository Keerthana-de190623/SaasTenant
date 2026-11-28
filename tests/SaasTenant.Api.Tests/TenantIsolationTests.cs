using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SaasTenant.Api.Auth;
using SaasTenant.Api.Dtos;
using SaasTenant.Domain.Entities;
using SaasTenant.Domain.Interfaces;
using SaasTenant.Infrastructure.Persistence;
using Xunit;

namespace SaasTenant.Api.Tests;

public sealed class TenantIsolationTests : IClassFixture<ApiFactory>
{
    private const string Password = "SuperSecret123!";
    private const string RefreshCookieName = "saastenant.refresh";
    private const string CsrfHeaderName = "X-Requested-With";
    private const string CsrfHeaderValue = "SaasTenant.Web";

    private readonly ApiFactory _factory;

    public TenantIsolationTests(ApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Register_Creates_Tenant_With_Admin_And_Login_Returns_A_Token()
    {
        var suffix = Unique();
        var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/register",
            RegisterRequest($"Tenant {suffix}", $"tenant-{suffix}", $"admin-{suffix}@example.test"));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        auth.Should().NotBeNull();
        auth!.AccessToken.Should().NotBeNullOrWhiteSpace();
        auth.Tenant.Slug.Should().Be($"tenant-{suffix}");
        auth.User.IsTenantAdmin.Should().BeTrue();

        var login = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest($"admin-{suffix}@example.test", Password));
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        (await login.Content.ReadFromJsonAsync<AuthResponse>())!.AccessToken.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task Invalid_Password_Is_Rejected()
    {
        var suffix = Unique();
        var client = _factory.CreateClient();
        await RegisterAsync(client, $"pwd-{suffix}", $"pwd-{suffix}@example.test");

        var login = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest($"pwd-{suffix}@example.test", "WrongPassword123!"));

        login.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Tenant_A_Cannot_Read_Or_Modify_Tenant_B_Projects()
    {
        var suffix = Unique();
        var clientA = _factory.CreateClient();
        var clientB = _factory.CreateClient();

        await RegisterAsync(clientA, $"alpha-{suffix}", $"alpha-{suffix}@example.test");
        await RegisterAsync(clientB, $"beta-{suffix}", $"beta-{suffix}@example.test");

        var createA = await clientA.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Alpha Secret Project", "Only tenant A", null));
        createA.StatusCode.Should().Be(HttpStatusCode.Created);
        var projectA = await createA.Content.ReadFromJsonAsync<ProjectDto>();

        var createB = await clientB.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest("Beta Internal Project", "Only tenant B", null));
        createB.StatusCode.Should().Be(HttpStatusCode.Created);
        var projectB = await createB.Content.ReadFromJsonAsync<ProjectDto>();

        var listA = await clientA.GetFromJsonAsync<PagedResult<ProjectDto>>("/api/projects");
        listA.Should().NotBeNull();
        listA!.Items.Should().ContainSingle(p => p.Id == projectA!.Id);
        listA.Items.Should().NotContain(p => p.Id == projectB!.Id);

        var listB = await clientB.GetFromJsonAsync<PagedResult<ProjectDto>>("/api/projects");
        listB!.Items.Should().ContainSingle(p => p.Id == projectB!.Id);
        listB.Items.Should().NotContain(p => p.Id == projectA!.Id);

        (await clientA.GetAsync($"/api/projects/{projectB!.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await PutProjectAsync(clientA, projectB.Id, "Hijacked by Tenant A", projectB.RowVersion))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await DeleteProjectAsync(clientA, projectB.Id, projectB.RowVersion))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Protected_Endpoint_Without_Token_Returns_Unauthorized()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/projects");

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Full_Project_Crud_Works_For_The_Owning_Tenant()
    {
        var suffix = Unique();
        var client = _factory.CreateClient();
        await RegisterAsync(client, $"crud-{suffix}", $"crud-{suffix}@example.test");

        var created = await client.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest($"Website {suffix}", "MVP build", "OnHold"));
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var project = await created.Content.ReadFromJsonAsync<ProjectDto>();
        project!.Status.Should().Be("OnHold");
        project.RowVersion.Should().NotBeNullOrWhiteSpace();

        var fetched = await client.GetFromJsonAsync<ProjectDto>($"/api/projects/{project.Id}");
        fetched!.Name.Should().Be($"Website {suffix}");
        fetched.RowVersion.Should().Be(project.RowVersion);

        var updated = await PutProjectAsync(client, project.Id, $"Website {suffix} v2", project.RowVersion,
            "Shipped", "Completed");
        updated.StatusCode.Should().Be(HttpStatusCode.OK);
        var updatedProject = (await updated.Content.ReadFromJsonAsync<ProjectDto>())!;
        updatedProject.Status.Should().Be("Completed");

        (await DeleteProjectAsync(client, project.Id, updatedProject.RowVersion))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.GetAsync($"/api/projects/{project.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Member_Can_Read_But_Cannot_Delete_Projects()
    {
        var suffix = Unique();
        var adminClient = _factory.CreateClient();
        var adminAuth = await RegisterAsync(adminClient, $"roles-{suffix}", $"roles-{suffix}@example.test");

        var created = await adminClient.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest($"Role test {suffix}", null, null));
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var project = await created.Content.ReadFromJsonAsync<ProjectDto>();

        var memberEmail = $"member-{suffix}@example.test";
        await AddMemberAsync(adminAuth.Tenant.Id, memberEmail);

        var memberClient = _factory.CreateClient();
        var login = await memberClient.PostAsJsonAsync("/api/auth/login",
            new LoginRequest(memberEmail, Password));
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var memberAuth = await login.Content.ReadFromJsonAsync<AuthResponse>();
        memberAuth!.User.IsTenantAdmin.Should().BeFalse();
        memberClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", memberAuth.AccessToken);

        // A member can collaborate within the tenant...
        (await memberClient.GetAsync($"/api/projects/{project!.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var renamed = await PutProjectAsync(memberClient, project.Id, $"Renamed {suffix}", project.RowVersion);
        renamed.StatusCode.Should().Be(HttpStatusCode.OK);
        var renamedProject = (await renamed.Content.ReadFromJsonAsync<ProjectDto>())!;

        // ...but deleting is reserved for the tenant admin.
        (await DeleteProjectAsync(memberClient, project.Id, renamedProject.RowVersion))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await DeleteProjectAsync(adminClient, project.Id, renamedProject.RowVersion))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Malformed_Json_Returns_400_ProblemDetails()
    {
        var client = _factory.CreateClient();

        var response = await client.PostAsync("/api/auth/login",
            new StringContent("{ this is not json", Encoding.UTF8, "application/json"));

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem!.Status.Should().Be(StatusCodes.Status400BadRequest);
        problem.Title.Should().Be("Bad Request");
    }

    [Fact]
    public async Task Concurrent_Registration_With_Same_Slug_Returns_One_201_And_One_409()
    {
        var suffix = Unique();
        var slug = $"race-{suffix}";
        using var clientA = _factory.CreateClient();
        using var clientB = _factory.CreateClient();

        var taskA = clientA.PostAsJsonAsync("/api/auth/register",
            RegisterRequest($"Race A {suffix}", slug, $"race-a-{suffix}@example.test"));
        var taskB = clientB.PostAsJsonAsync("/api/auth/register",
            RegisterRequest($"Race B {suffix}", slug, $"race-b-{suffix}@example.test"));
        var responses = await Task.WhenAll(taskA, taskB);

        responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.Conflict).Should().Be(1);
    }

    [Fact]
    public async Task Stale_If_Match_Returns_409_And_Missing_If_Match_Returns_400()
    {
        var suffix = Unique();
        var client = _factory.CreateClient();
        var auth = await RegisterAsync(client, $"etag-{suffix}", $"etag-{suffix}@example.test");

        var created = await client.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest($"Versioned {suffix}", null, null));
        var project = (await created.Content.ReadFromJsonAsync<ProjectDto>())!;

        var secondClient = _factory.CreateClient();
        secondClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", auth.AccessToken);

        var firstUpdate = await PutProjectAsync(secondClient, project.Id, "First writer", project.RowVersion);
        firstUpdate.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = (await firstUpdate.Content.ReadFromJsonAsync<ProjectDto>())!;
        updated.RowVersion.Should().NotBe(project.RowVersion);

        // First client still holds the original version: it must not overwrite.
        (await PutProjectAsync(client, project.Id, "Stale writer", project.RowVersion))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await DeleteProjectAsync(client, project.Id, project.RowVersion))
            .StatusCode.Should().Be(HttpStatusCode.Conflict);

        var missingHeader = new HttpRequestMessage(HttpMethod.Put, $"/api/projects/{project.Id}")
        {
            Content = JsonContent.Create(new UpdateProjectRequest("No version", null, null))
        };
        (await client.SendAsync(missingHeader)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await DeleteProjectAsync(secondClient, project.Id, updated.RowVersion))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Refresh_Rotates_Hashes_And_Detects_Reuse_And_Logout_Revokes_Family()
    {
        var suffix = Unique();
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = false
        });

        var register = await client.PostAsJsonAsync("/api/auth/register",
            RegisterRequest($"session-{suffix}", $"session-{suffix}", $"session-{suffix}@example.test"));
        register.StatusCode.Should().Be(HttpStatusCode.Created);
        var auth = (await register.Content.ReadFromJsonAsync<AuthResponse>())!;

        var cookieHeader = register.Headers.GetValues("Set-Cookie").First();
        cookieHeader.ToLowerInvariant().Should().Contain("httponly");
        cookieHeader.ToLowerInvariant().Should().Contain("samesite=strict");
        cookieHeader.ToLowerInvariant().Should().Contain("path=/api/auth");

        var firstRefreshToken = CookieValue(register, RefreshCookieName)!;
        firstRefreshToken.Should().NotBeNullOrWhiteSpace();

        var rotated = await client.SendAsync(RefreshRequest(firstRefreshToken));
        rotated.StatusCode.Should().Be(HttpStatusCode.OK);
        var rotatedAuth = (await rotated.Content.ReadFromJsonAsync<AuthResponse>())!;
        rotatedAuth.AccessToken.Should().NotBe(auth.AccessToken);
        var secondRefreshToken = CookieValue(rotated, RefreshCookieName)!;
        secondRefreshToken.Should().NotBe(firstRefreshToken);

        // Replaying the consumed token is treated as theft: revoke the family.
        (await client.SendAsync(RefreshRequest(firstRefreshToken)))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.SendAsync(RefreshRequest(secondRefreshToken)))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        await AssertOnlyHashIsStoredAsync(auth.Tenant.Id, firstRefreshToken);

        // A fresh login creates a new family that logout cleanly revokes.
        var login = await client.PostAsJsonAsync("/api/auth/login",
            new LoginRequest($"session-{suffix}@example.test", Password));
        var loginToken = CookieValue(login, RefreshCookieName)!;
        var activeSession = await client.SendAsync(RefreshRequest(loginToken));
        activeSession.StatusCode.Should().Be(HttpStatusCode.OK);
        var activeToken = CookieValue(activeSession, RefreshCookieName)!;

        var logout = await client.SendAsync(RefreshRequest(activeToken, "/api/auth/logout"));
        logout.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await client.SendAsync(RefreshRequest(activeToken)))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Refresh_Requires_Csrf_Header()
    {
        var suffix = Unique();
        var client = _factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = false
        });
        var register = await client.PostAsJsonAsync("/api/auth/register",
            RegisterRequest($"csrf-{suffix}", $"csrf-{suffix}", $"csrf-{suffix}@example.test"));
        var cookie = CookieValue(register, RefreshCookieName)!;

        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/refresh")
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json")
        };
        request.Headers.TryAddWithoutValidation("Cookie", $"{RefreshCookieName}={cookie}");

        (await client.SendAsync(request)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Audit_Log_Is_Tenant_Scoped_And_Admin_Only()
    {
        var suffix = Unique();
        var clientA = _factory.CreateClient();
        var clientB = _factory.CreateClient();
        var authA = await RegisterAsync(clientA, $"audit-a-{suffix}", $"audit-a-{suffix}@example.test");
        var authB = await RegisterAsync(clientB, $"audit-b-{suffix}", $"audit-b-{suffix}@example.test");

        var createdA = await clientA.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest($"Audit A {suffix}", null, null));
        var projectA = (await createdA.Content.ReadFromJsonAsync<ProjectDto>())!;
        var renamed = await PutProjectAsync(clientA, projectA.Id, "Audit A renamed", projectA.RowVersion);
        renamed.StatusCode.Should().Be(HttpStatusCode.OK);
        var renamedProject = (await renamed.Content.ReadFromJsonAsync<ProjectDto>())!;
        (await DeleteProjectAsync(clientA, projectA.Id, renamedProject.RowVersion))
            .StatusCode.Should().Be(HttpStatusCode.NoContent);

        var createdB = await clientB.PostAsJsonAsync("/api/projects",
            new CreateProjectRequest($"Audit B {suffix}", null, null));
        var projectB = (await createdB.Content.ReadFromJsonAsync<ProjectDto>())!;

        var auditA = await clientA.GetFromJsonAsync<PagedResult<AuditLogDto>>("/api/audit");
        auditA.Should().NotBeNull();
        auditA!.TotalCount.Should().Be(3);
        auditA.Items.Select(a => a.Action).Should().BeEquivalentTo(new[]
        {
            "Project.Created", "Project.Updated", "Project.Deleted"
        });
        auditA.Items.Should().OnlyContain(a => a.ActorEmail == $"audit-a-{suffix}@example.test");
        auditA.Items.Should().NotContain(a => a.EntityId == projectB.Id.ToString());

        var auditB = await clientB.GetFromJsonAsync<PagedResult<AuditLogDto>>("/api/audit");
        auditB!.TotalCount.Should().Be(1);
        auditB.Items.Single().EntityId.Should().Be(projectB.Id.ToString());

        var memberEmail = $"audit-member-{suffix}@example.test";
        await AddMemberAsync(authA.Tenant.Id, memberEmail);
        var memberClient = _factory.CreateClient();
        var memberLogin = await memberClient.PostAsJsonAsync("/api/auth/login",
            new LoginRequest(memberEmail, Password));
        var memberAuth = (await memberLogin.Content.ReadFromJsonAsync<AuthResponse>())!;
        memberClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", memberAuth.AccessToken);
        (await memberClient.GetAsync("/api/audit")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        tenantContext.SetTenant(authA.Tenant.Id);
        (await db.AuditLogs.CountAsync()).Should().Be(3);
        (await db.AuditLogs.AnyAsync(a => a.TenantId == authB.Tenant.Id)).Should().BeFalse();
    }

    private async Task AssertOnlyHashIsStoredAsync(Guid tenantId, string rawToken)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        tenantContext.SetTenant(tenantId);

        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken)));
        (await db.RefreshTokens.AnyAsync(t => t.TokenHash == hash)).Should().BeTrue();
        (await db.RefreshTokens.AnyAsync(t => t.TokenHash == rawToken)).Should().BeFalse();
    }

    private static HttpRequestMessage RefreshRequest(string? cookie, string path = "/api/auth/refresh")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent("{}", Encoding.UTF8, "application/json")
        };
        request.Headers.TryAddWithoutValidation(CsrfHeaderName, CsrfHeaderValue);
        if (!string.IsNullOrWhiteSpace(cookie))
            request.Headers.TryAddWithoutValidation("Cookie", $"{RefreshCookieName}={cookie}");
        return request;
    }

    private static string? CookieValue(HttpResponseMessage response, string name)
    {
        if (!response.Headers.TryGetValues("Set-Cookie", out var values))
            return null;

        var header = values.FirstOrDefault(v => v.StartsWith($"{name}=", StringComparison.OrdinalIgnoreCase));
        if (header is null)
            return null;

        var value = header.Split(';')[0];
        return value[(name.Length + 1)..];
    }

    private static async Task<HttpResponseMessage> PutProjectAsync(
        HttpClient client,
        Guid id,
        string name,
        string rowVersion,
        string? description = null,
        string? status = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, $"/api/projects/{id}")
        {
            Content = JsonContent.Create(new UpdateProjectRequest(name, description, status))
        };
        request.Headers.TryAddWithoutValidation("If-Match", $"\"{rowVersion}\"");
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> DeleteProjectAsync(
        HttpClient client,
        Guid id,
        string rowVersion)
    {
        var request = new HttpRequestMessage(HttpMethod.Delete, $"/api/projects/{id}");
        request.Headers.TryAddWithoutValidation("If-Match", $"\"{rowVersion}\"");
        return await client.SendAsync(request);
    }

    private async Task AddMemberAsync(Guid tenantId, string email)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var tenantContext = scope.ServiceProvider.GetRequiredService<ITenantContext>();
        var passwords = scope.ServiceProvider.GetRequiredService<IPasswordService>();

        tenantContext.SetTenant(tenantId);
        db.Users.Add(new ApplicationUser
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            PasswordHash = passwords.Hash(Password),
            DisplayName = "Test Member",
            IsTenantAdmin = false
        });
        await db.SaveChangesAsync();
    }

    private async Task<AuthResponse> RegisterAsync(HttpClient client, string slug, string email)
    {
        var response = await client.PostAsJsonAsync("/api/auth/register",
            RegisterRequest($"Tenant {slug}", slug, email));
        response.EnsureSuccessStatusCode();

        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>();
        auth.Should().NotBeNull();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        return auth;
    }

    private static RegisterRequest RegisterRequest(string tenantName, string slug, string email) =>
        new(tenantName, slug, email, Password, null);

    private static string Unique() => Guid.NewGuid().ToString("N")[..8];
}
