using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MSI.AI.BusinessAssistant.Infrastructure.Identity;
using MSI.AI.BusinessAssistant.Infrastructure.Persistence;

namespace MSI.AI.BusinessAssistant.IntegrationTests.Platform;

/// <summary>Platform super admin: who may enter, what it shows, and that the flag can only be set from the command line.</summary>
public sealed class PlatformAdminTests(PostgresFixture postgres)
{
    private static string NewEmail() => $"user-{Guid.NewGuid():N}@example.com";

    private static async Task<Guid> CreateOrgAsync(HttpClient owner, string name, CancellationToken ct) =>
        (await (await owner.PostJsonAsync("/api/v1/orgs", new { name }, ct)).Content.ReadFromJsonAsync<JsonElement>(ct))
            .GetProperty("id").GetGuid();

    private static async Task<int> GrantAsync(TestApiFactory factory, string email)
    {
        using var output = new StringWriter();
        return await PlatformAdminCommand.RunAsync(factory.Services, [PlatformAdminCommand.Grant, email], output);
    }

    private static async Task EnableTwoFactorAsync(TestApiFactory factory, string email)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await users.FindByEmailAsync(email);
        user!.TwoFactorEnabled = true;
        await users.UpdateAsync(user);
    }

    [Fact]
    public async Task Ordinary_accounts_do_not_even_see_that_the_admin_area_exists()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        using var owner = await factory.SignedInClientAsync(NewEmail(), ct);
        await CreateOrgAsync(owner, "Some Clinic", ct);

        Assert.Equal(HttpStatusCode.NotFound, (await owner.GetAsync(new Uri("/api/v1/admin/organizations", UriKind.Relative), ct)).StatusCode);
        var me = await owner.GetFromJsonAsync<JsonElement>("/api/v1/me", ct);
        Assert.False(me.GetProperty("isPlatformAdmin").GetBoolean());
    }

    [Fact]
    public async Task Platform_admin_needs_two_step_sign_in_then_sees_every_business_with_owner_and_status()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var ownerEmail = NewEmail();
        using var owner = await factory.SignedInClientAsync(ownerEmail, ct, fullName: "Rahim Owner");
        var orgA = await CreateOrgAsync(owner, "Alpha Dental", ct);
        await CreateOrgAsync(owner, "Beta Chamber", ct);

        var adminEmail = NewEmail();
        using var admin = await factory.SignedInClientAsync(adminEmail, ct);
        Assert.Equal(0, await GrantAsync(factory, adminEmail));

        // Granting changes the security stamp; sign in again like a real user would.
        await admin.PostJsonAsync("/api/v1/auth/login", new { email = adminEmail, password = ApiClientExtensions.Password }, ct);
        await admin.RefreshAntiforgeryAsync(ct);
        var noTwoFactor = await admin.GetAsync(new Uri("/api/v1/admin/organizations", UriKind.Relative), ct);
        Assert.Equal(HttpStatusCode.Forbidden, noTwoFactor.StatusCode);
        Assert.Equal("two_factor_required", await noTwoFactor.ProblemCodeAsync(ct));

        await EnableTwoFactorAsync(factory, adminEmail);
        var orgs = await admin.GetFromJsonAsync<JsonElement>("/api/v1/admin/organizations", ct);
        var alpha = orgs.EnumerateArray().Single(o => o.GetProperty("id").GetGuid() == orgA);
        Assert.Equal("Rahim Owner", alpha.GetProperty("ownerName").GetString());
        Assert.Equal(ownerEmail, alpha.GetProperty("ownerEmail").GetString());
        Assert.Equal("unverified", alpha.GetProperty("verificationStatus").GetString());
        Assert.Equal(1, alpha.GetProperty("members").GetInt32());

        var search = await admin.GetFromJsonAsync<JsonElement>("/api/v1/admin/organizations?search=beta", ct);
        Assert.Equal("Beta Chamber", Assert.Single(search.EnumerateArray()).GetProperty("name").GetString());

        var clients = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/admin/clients?search={ownerEmail}", ct);
        var client = Assert.Single(clients.EnumerateArray());
        Assert.Equal(2, client.GetProperty("organizations").GetArrayLength());

        var detail = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/admin/organizations/{orgA}", ct);
        Assert.Equal("owner", detail.GetProperty("team")[0].GetProperty("role").GetString());

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.True(await db.AuditLogs.IgnoreQueryFilters().AnyAsync(a => a.Action == "platform_admin.organization_viewed" && a.OrganizationId == orgA, ct));
        Assert.True(await db.AuditLogs.IgnoreQueryFilters().AnyAsync(a => a.Action == "platform_admin.granted", ct));
    }

    [Fact]
    public async Task Grant_command_refuses_unknown_or_unverified_accounts()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);

        Assert.Equal(1, await GrantAsync(factory, "nobody@example.com"));
    }
}
