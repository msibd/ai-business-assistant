using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Domain.Organizations;
using MSI.AI.BusinessAssistant.Infrastructure.Persistence;

namespace MSI.AI.BusinessAssistant.IntegrationTests.Organizations;

public sealed class OrganizationTests(PostgresFixture postgres)
{
    private static string NewEmail() => $"user-{Guid.NewGuid():N}@example.com";

    private static async Task<Guid> CreateOrgAsync(HttpClient client, string name, CancellationToken ct, string? slug = null)
    {
        var response = await client.PostJsonAsync("/api/v1/orgs", new { name, slug }, ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
    }

    /// <summary>Adds a membership directly (member management endpoints come in slice 2.2).</summary>
    private static async Task AddMemberAsync(TestApiFactory factory, Guid orgId, string email, OrganizationRole role, CancellationToken ct)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userId = await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync(ct);
        scope.ServiceProvider.GetRequiredService<ITenantContext>().Set(orgId, OrganizationRole.Owner);
        db.OrganizationMembers.Add(OrganizationMember.Create(orgId, userId, role, DateTimeOffset.UtcNow));
        await db.SaveChangesAsync(ct);
    }

    [Fact]
    public async Task Creating_an_organization_makes_the_caller_its_owner()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        using var client = await factory.SignedInClientAsync(NewEmail(), ct);

        var orgId = await CreateOrgAsync(client, "Smile Dental Care", ct);

        var me = await client.GetFromJsonAsync<JsonElement>("/api/v1/me", ct);
        var membership = me.GetProperty("memberships")[0];
        Assert.Equal(orgId, membership.GetProperty("organizationId").GetGuid());
        Assert.Equal("owner", membership.GetProperty("role").GetString());
        Assert.Equal("smile-dental-care", membership.GetProperty("slug").GetString());
        Assert.NotEqual(Guid.Empty, membership.GetProperty("memberId").GetGuid()); // the inbox uses it for "assign to me"

        var org = await client.GetFromJsonAsync<JsonElement>($"/api/v1/orgs/{orgId}", ct);
        Assert.Equal("healthcare", org.GetProperty("industry").GetString());
        Assert.Equal("Asia/Dhaka", org.GetProperty("timezone").GetString());
        Assert.Equal("BDT", org.GetProperty("currency").GetString());
    }

    [Fact]
    public async Task Bangla_name_gets_a_generated_ascii_slug()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        using var client = await factory.SignedInClientAsync(NewEmail(), ct);

        var response = await client.PostJsonAsync("/api/v1/orgs", new { name = "হাসি ডেন্টাল কেয়ার" }, ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var org = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal("হাসি ডেন্টাল কেয়ার", org.GetProperty("name").GetString());
        Assert.StartsWith("clinic-", org.GetProperty("slug").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Taken_slug_returns_conflict()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        using var client = await factory.SignedInClientAsync(NewEmail(), ct);
        await CreateOrgAsync(client, "First", ct, slug: "my-clinic");

        var response = await client.PostJsonAsync("/api/v1/orgs", new { name = "Second", slug = "my-clinic" }, ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("slug_taken", await response.ProblemCodeAsync(ct));
    }

    [Fact]
    public async Task Other_tenants_cannot_read_or_change_an_organization_and_cannot_learn_it_exists()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        using var owner = await factory.SignedInClientAsync(NewEmail(), ct);
        using var stranger = await factory.SignedInClientAsync(NewEmail(), ct);
        var orgId = await CreateOrgAsync(owner, "Clinic A", ct);

        var read = await stranger.GetAsync(new Uri($"/api/v1/orgs/{orgId}", UriKind.Relative), ct);
        var update = await stranger.PatchAsJsonAsync($"/api/v1/orgs/{orgId}", new { name = "Hacked", timezone = "Asia/Dhaka", locale = "bn" }, ct);
        var missing = await stranger.GetAsync(new Uri($"/api/v1/orgs/{Guid.CreateVersion7()}", UriKind.Relative), ct);

        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, update.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode); // same answer as an existing foreign org

        var org = await owner.GetFromJsonAsync<JsonElement>($"/api/v1/orgs/{orgId}", ct);
        Assert.Equal("Clinic A", org.GetProperty("name").GetString());
    }

    [Theory]
    [InlineData(OrganizationRole.Viewer, HttpStatusCode.OK, HttpStatusCode.Forbidden)]
    [InlineData(OrganizationRole.Agent, HttpStatusCode.OK, HttpStatusCode.Forbidden)]
    [InlineData(OrganizationRole.Admin, HttpStatusCode.OK, HttpStatusCode.OK)]
    public async Task Role_matrix_for_organization_profile(OrganizationRole role, HttpStatusCode read, HttpStatusCode update)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        using var owner = await factory.SignedInClientAsync(NewEmail(), ct);
        var memberEmail = NewEmail();
        using var member = await factory.SignedInClientAsync(memberEmail, ct);
        var orgId = await CreateOrgAsync(owner, "Role Clinic", ct);
        await AddMemberAsync(factory, orgId, memberEmail, role, ct);

        var readResponse = await member.GetAsync(new Uri($"/api/v1/orgs/{orgId}", UriKind.Relative), ct);
        var updateResponse = await member.PatchAsJsonAsync($"/api/v1/orgs/{orgId}",
            new { name = "Renamed", timezone = "Asia/Dhaka", locale = "en" }, ct);

        Assert.Equal(read, readResponse.StatusCode);
        Assert.Equal(update, updateResponse.StatusCode);
    }

    [Fact]
    public async Task Unauthenticated_requests_get_401()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        using var client = factory.CreateBrowserClient();

        var response = await client.GetAsync(new Uri($"/api/v1/orgs/{Guid.CreateVersion7()}", UriKind.Relative), ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Update_validates_input_and_writes_audit_record()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        using var owner = await factory.SignedInClientAsync(NewEmail(), ct);
        var orgId = await CreateOrgAsync(owner, "Audit Clinic", ct);

        var invalid = await owner.PatchAsJsonAsync($"/api/v1/orgs/{orgId}", new { name = "X", timezone = "Mars/Base", locale = "fr" }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);

        var valid = await owner.PatchAsJsonAsync($"/api/v1/orgs/{orgId}", new { name = "Audit Clinic 2", timezone = "Asia/Dhaka", locale = "en" }, ct);
        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);

        await using var scope = factory.Services.CreateAsyncScope();
        var actions = await scope.ServiceProvider.GetRequiredService<AppDbContext>().AuditLogs
            .Where(a => a.OrganizationId == orgId).Select(a => a.Action).ToListAsync(ct);
        Assert.Contains("organization.created", actions);
        Assert.Contains("organization.updated", actions);
    }

    [Fact]
    public async Task Tenant_write_guard_blocks_writing_rows_of_another_tenant()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var email = NewEmail();
        using var owner = await factory.SignedInClientAsync(email, ct);
        var orgA = await CreateOrgAsync(owner, "Clinic A", ct);
        var orgB = await CreateOrgAsync(owner, "Clinic B", ct);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userId = await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync(ct);
        scope.ServiceProvider.GetRequiredService<ITenantContext>().Set(orgA, OrganizationRole.Owner);
        db.OrganizationMembers.Add(OrganizationMember.Create(orgB, userId, OrganizationRole.Viewer, DateTimeOffset.UtcNow));

        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(ct));
    }

    [Fact]
    public async Task Tenant_query_filter_returns_only_current_tenant_members()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        using var owner = await factory.SignedInClientAsync(NewEmail(), ct);
        var orgA = await CreateOrgAsync(owner, "Clinic A", ct);
        await CreateOrgAsync(owner, "Clinic B", ct);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        Assert.Equal(0, await db.OrganizationMembers.CountAsync(ct)); // no tenant set → nothing visible
        scope.ServiceProvider.GetRequiredService<ITenantContext>().Set(orgA, OrganizationRole.Owner);
        var visible = await db.OrganizationMembers.Select(m => m.OrganizationId).ToListAsync(ct);
        Assert.Equal([orgA], visible);
    }
}
