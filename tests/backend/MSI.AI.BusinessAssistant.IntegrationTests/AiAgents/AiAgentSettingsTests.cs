using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Application.Features.AiAgents;
using MSI.AI.BusinessAssistant.Domain.AiAgents;
using MSI.AI.BusinessAssistant.Domain.Organizations;
using MSI.AI.BusinessAssistant.Infrastructure.Persistence;

namespace MSI.AI.BusinessAssistant.IntegrationTests.AiAgents;

/// <summary>AI assistant settings API, monthly usage limits and cost recording (Phase 5.1).</summary>
public sealed class AiAgentSettingsTests(PostgresFixture postgres)
{
    private static string NewEmail() => $"user-{Guid.NewGuid():N}@example.com";

    private static async Task<(HttpClient Owner, Guid OrgId)> OrgAsync(TestApiFactory factory, CancellationToken ct, string name = "AI Clinic")
    {
        var owner = await factory.SignedInClientAsync(NewEmail(), ct);
        var created = await owner.PostJsonAsync("/api/v1/orgs", new { name }, ct);
        return (owner, (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid());
    }

    private static object ValidSettings(bool enabled = true, string tone = "friendly", string end = "21:00") => new
    {
        name = "Smile Assistant",
        isEnabled = enabled,
        tone,
        languageMode = "auto",
        customInstructions = "রোগীদের সাথে নম্রভাবে কথা বলুন।",
        greetingMessage = "আসসালামু আলাইকুম! কীভাবে সাহায্য করতে পারি?",
        clinicInfo = "Chamber: House 12, Road 27, Dhanmondi. Parking available.",
        handoffKeywords = new[] { "ডাক্তারের সাথে কথা", "complaint" },
        businessHours = new[] { new { weekday = 6, start = "17:00", end } },
        outsideHoursBehavior = "reply_and_inform_closed",
        modelTier = "standard",
        bookingMode = "instant",
    };

    [Fact]
    public async Task New_business_gets_safe_defaults_with_ai_switched_off()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var (owner, orgId) = await OrgAsync(factory, ct);

        var agent = await owner.GetFromJsonAsync<JsonElement>($"/api/v1/orgs/{orgId}/ai/agent", ct);

        Assert.False(agent.GetProperty("isEnabled").GetBoolean());
        Assert.Equal("instant", agent.GetProperty("bookingMode").GetString());
        Assert.True(agent.GetProperty("aiAvailable").GetBoolean()); // the test host configures a (fake) key
        Assert.Equal(JsonValueKind.Null, agent.GetProperty("updatedAt").ValueKind);
    }

    [Fact]
    public async Task Admin_saves_settings_and_the_change_is_audited_without_the_free_text()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var (owner, orgId) = await OrgAsync(factory, ct);

        var saved = await owner.PutAsJsonAsync($"/api/v1/orgs/{orgId}/ai/agent", ValidSettings(), ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var again = await owner.PutAsJsonAsync($"/api/v1/orgs/{orgId}/ai/agent", ValidSettings(tone: "formal"), ct);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);

        var agent = await owner.GetFromJsonAsync<JsonElement>($"/api/v1/orgs/{orgId}/ai/agent", ct);
        Assert.True(agent.GetProperty("isEnabled").GetBoolean());
        Assert.Equal("formal", agent.GetProperty("tone").GetString());
        Assert.Equal("17:00", agent.GetProperty("businessHours")[0].GetProperty("start").GetString());
        Assert.Equal(2, agent.GetProperty("handoffKeywords").GetArrayLength());

        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().Set(orgId, OrganizationRole.Owner);
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(1, await db.AiAgents.CountAsync(ct)); // updated in place, not duplicated
        var audits = await db.AuditLogs.IgnoreQueryFilters().Where(a => a.OrganizationId == orgId && a.Action.StartsWith("ai_agent."))
            .OrderBy(a => a.CreatedAt).ToListAsync(ct);
        Assert.Equal(["ai_agent.enabled", "ai_agent.updated"], audits.Select(a => a.Action).ToList());
        Assert.All(audits, a => Assert.DoesNotContain("Dhanmondi", a.Data ?? "", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Invalid_settings_are_rejected_with_field_errors()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var (owner, orgId) = await OrgAsync(factory, ct);

        var badTone = await owner.PutAsJsonAsync($"/api/v1/orgs/{orgId}/ai/agent", ValidSettings(tone: "rude"), ct);
        var badHours = await owner.PutAsJsonAsync($"/api/v1/orgs/{orgId}/ai/agent", ValidSettings(end: "16:00"), ct);

        Assert.Equal(HttpStatusCode.BadRequest, badTone.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badHours.StatusCode);
    }

    [Fact]
    public async Task Only_admins_see_settings_and_other_businesses_never_do()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var (owner, orgId) = await OrgAsync(factory, ct);
        await owner.PutAsJsonAsync($"/api/v1/orgs/{orgId}/ai/agent", ValidSettings(), ct);

        var agentEmail = NewEmail();
        using var agentClient = await factory.SignedInClientAsync(agentEmail, ct);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            scope.ServiceProvider.GetRequiredService<ITenantContext>().Set(orgId, OrganizationRole.Owner);
            var userId = await db.Users.Where(u => u.Email == agentEmail).Select(u => u.Id).SingleAsync(ct);
            db.OrganizationMembers.Add(OrganizationMember.Create(orgId, userId, OrganizationRole.Agent, DateTimeOffset.UtcNow));
            await db.SaveChangesAsync(ct);
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await agentClient.GetAsync(new Uri($"/api/v1/orgs/{orgId}/ai/agent", UriKind.Relative), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await agentClient.PutAsJsonAsync($"/api/v1/orgs/{orgId}/ai/agent", ValidSettings(), ct)).StatusCode);

        var (otherOwner, otherOrg) = await OrgAsync(factory, ct, "Other Clinic");
        Assert.Equal(HttpStatusCode.NotFound, (await otherOwner.GetAsync(new Uri($"/api/v1/orgs/{orgId}/ai/agent", UriKind.Relative), ct)).StatusCode);
        var own = await otherOwner.GetFromJsonAsync<JsonElement>($"/api/v1/orgs/{otherOrg}/ai/agent", ct);
        Assert.NotEqual("Smile Assistant", own.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Monthly_limit_holds_under_concurrent_replies()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var (_, orgId) = await OrgAsync(factory, ct);
        var month = new DateOnly(2026, 11, 1);

        async Task<int?> Consume()
        {
            await using var scope = factory.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ITenantContext>().Set(orgId, OrganizationRole.Owner);
            return await scope.ServiceProvider.GetRequiredService<IAiUsageCounter>().TryConsumeReplyAsync(month, 4, ct);
        }

        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Consume()));

        Assert.Equal(4, results.Count(r => r is not null));
        Assert.Equal([1, 2, 3, 4], results.Where(r => r is not null).Select(r => r!.Value).Order().ToList());
    }

    [Fact]
    public async Task Recorded_runs_add_their_estimated_cost_to_the_month_and_show_in_usage()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var (owner, orgId) = await OrgAsync(factory, ct);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ITenantContext>().Set(orgId, OrganizationRole.Owner);
            var usage = scope.ServiceProvider.GetRequiredService<AiUsageService>();
            Assert.True(await usage.TryStartReplyAsync(ct));
            var run = await usage.RecordAsync(new AiRunResult(null, null, false, "claude-haiku-5-5",
                new AiTokenUsage(4_000, 0, 300), 900, 1, AiRunOutcome.Replied, null), ct);
            Assert.Equal(0.00055m, run.EstimatedCostUsd); // prices from appsettings.json
        }

        var report = await owner.GetFromJsonAsync<JsonElement>($"/api/v1/orgs/{orgId}/ai/usage", ct);
        Assert.Equal(1, report.GetProperty("replies").GetInt32());
        Assert.Equal(200, report.GetProperty("replyLimit").GetInt32());
        Assert.Equal(0.00055m, report.GetProperty("estimatedCostUsd").GetDecimal());
    }
}
