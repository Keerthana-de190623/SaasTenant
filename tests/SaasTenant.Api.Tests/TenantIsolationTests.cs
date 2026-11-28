using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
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
        (await clientA.PutAsJsonAsync($"/api/projects/{projectB.Id}",
            new UpdateProjectRequest("Hijacked by Tenant A", null, null)))
            .StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await clientA.DeleteAsync($"/api/projects/{projectB.Id}"))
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

        var fetched = await client.GetFromJsonAsync<ProjectDto>($"/api/projects/{project.Id}");
        fetched!.Name.Should().Be($"Website {suffix}");

        var updated = await client.PutAsJsonAsync($"/api/projects/{project.Id}",
            new UpdateProjectRequest($"Website {suffix} v2", "Shipped", "Completed"));
        updated.StatusCode.Should().Be(HttpStatusCode.OK);
        (await updated.Content.ReadFromJsonAsync<ProjectDto>())!.Status.Should().Be("Completed");

        (await client.DeleteAsync($"/api/projects/{project.Id}"))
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
        (await memberClient.PutAsJsonAsync($"/api/projects/{project.Id}",
            new UpdateProjectRequest($"Renamed {suffix}", null, null)))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // ...but deleting is reserved for the tenant admin.
        (await memberClient.DeleteAsync($"/api/projects/{project.Id}"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await adminClient.DeleteAsync($"/api/projects/{project.Id}"))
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
