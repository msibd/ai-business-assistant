using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Domain.Organizations;
using MSI.AI.BusinessAssistant.Infrastructure.Jobs;
using MSI.AI.BusinessAssistant.Infrastructure.Persistence;

namespace MSI.AI.BusinessAssistant.IntegrationTests.Messaging;

/// <summary>Facebook Page connection, Meta webhooks, the job worker and the inbox, with Meta replaced by a fake.</summary>
public sealed class InboxTests(PostgresFixture postgres)
{
    private const string PageId = "1001";

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@example.com";

    private sealed record Clinic(HttpClient Owner, Guid OrgId);

    private static async Task<Clinic> ClinicWithPageAsync(TestApiFactory factory, CancellationToken ct, string pageId = PageId)
    {
        var owner = await factory.SignedInClientAsync(NewEmail(), ct);
        var created = await owner.PostJsonAsync("/api/v1/orgs", new { name = "Inbox Clinic" }, ct);
        var orgId = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        var connect = await owner.PostJsonAsync($"/api/v1/orgs/{orgId}/channels/facebook/connect",
            new { userAccessToken = "short-token", pageIds = new[] { pageId } }, ct);
        Assert.Equal(HttpStatusCode.OK, connect.StatusCode);
        return new Clinic(owner, orgId);
    }

    private static string MessengerPayload(string pageId, string psid, string mid, string? text, DateTimeOffset at, bool echo = false)
    {
        var message = echo
            ? (object)new { mid, text, is_echo = true, app_id = 26390203743090 }
            : new { mid, text };
        var item = echo
            ? new { sender = new { id = pageId }, recipient = new { id = psid }, timestamp = at.ToUnixTimeMilliseconds(), message }
            : new { sender = new { id = psid }, recipient = new { id = pageId }, timestamp = at.ToUnixTimeMilliseconds(), message };
        return JsonSerializer.Serialize(new { @object = "page", entry = new[] { new { id = pageId, time = at.ToUnixTimeMilliseconds(), messaging = new[] { item } } } });
    }

    private static async Task<HttpResponseMessage> PostWebhookAsync(TestApiFactory factory, string body, CancellationToken ct, string? signature = null)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/meta") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        var raw = Encoding.UTF8.GetBytes(body);
        request.Headers.Add("X-Hub-Signature-256", signature ??
            "sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(TestApiFactory.MetaAppSecret), raw)));
        return await client.SendAsync(request, ct);
    }

    private static async Task RunJobsAsync(TestApiFactory factory, CancellationToken ct)
    {
        var runner = factory.Services.GetRequiredService<JobRunner>();
        while (await runner.RunDueJobsAsync(ct) > 0)
        {
        }
    }

    private static async Task<JsonElement[]> ConversationsAsync(HttpClient client, Guid orgId, CancellationToken ct) =>
        [.. (await client.GetFromJsonAsync<JsonElement>($"/api/v1/orgs/{orgId}/conversations", ct)).EnumerateArray()];

    [Fact]
    public async Task Webhook_verification_echoes_the_challenge_only_for_the_right_token()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        using var client = factory.CreateClient();

        var ok = await client.GetAsync(new Uri($"/webhooks/meta?hub.mode=subscribe&hub.verify_token={TestApiFactory.MetaVerifyToken}&hub.challenge=12345", UriKind.Relative), ct);
        var bad = await client.GetAsync(new Uri("/webhooks/meta?hub.mode=subscribe&hub.verify_token=wrong&hub.challenge=12345", UriKind.Relative), ct);

        Assert.Equal("12345", await ok.Content.ReadAsStringAsync(ct));
        Assert.Equal(HttpStatusCode.Forbidden, bad.StatusCode);
    }

    [Fact]
    public async Task Webhook_with_wrong_signature_is_rejected_and_nothing_is_stored()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var body = MessengerPayload(PageId, "psid-1", "m_forged", "hi", DateTimeOffset.UtcNow);

        var forged = await PostWebhookAsync(factory, body, ct, signature: "sha256=" + new string('0', 64));
        var missing = await PostWebhookAsync(factory, body, ct, signature: "");

        Assert.Equal(HttpStatusCode.Unauthorized, forged.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, missing.StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<AppDbContext>().InboundWebhookEvents.CountAsync(ct));
    }

    [Fact]
    public async Task Connecting_a_page_stores_the_token_encrypted_and_subscribes_the_app()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await ClinicWithPageAsync(factory, ct);

        var channels = await c.Owner.GetFromJsonAsync<JsonElement>($"/api/v1/orgs/{c.OrgId}/channels", ct);
        var channel = Assert.Single(channels.EnumerateArray());
        Assert.Equal("Smile Dental Page", channel.GetProperty("name").GetString());
        Assert.Equal("active", channel.GetProperty("status").GetString());
        Assert.DoesNotContain("token", channel.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains(PageId, factory.Messenger.Subscribed);

        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().Set(c.OrgId, OrganizationRole.Owner);
        var stored = await scope.ServiceProvider.GetRequiredService<AppDbContext>().ChannelConnections.SingleAsync(ct);
        Assert.DoesNotContain("page-token-1001-secret", Encoding.UTF8.GetString(stored.AccessTokenCiphertext), StringComparison.Ordinal);
        Assert.Equal("page-token-1001-secret",
            scope.ServiceProvider.GetRequiredService<ITokenProtector>().Unprotect(stored.AccessTokenCiphertext, stored.TokenKeyVersion));
    }

    [Fact]
    public async Task Incoming_message_becomes_a_conversation_once_even_if_meta_retries()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await ClinicWithPageAsync(factory, ct);
        var body = MessengerPayload(PageId, "psid-77", "m_hello_1", "ভাই, কাল সিরিয়াল আছে?", DateTimeOffset.UtcNow);

        Assert.Equal(HttpStatusCode.OK, (await PostWebhookAsync(factory, body, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PostWebhookAsync(factory, body, ct)).StatusCode); // Meta retry
        await RunJobsAsync(factory, ct);

        var conversation = Assert.Single(await ConversationsAsync(c.Owner, c.OrgId, ct));
        Assert.Equal("Patient psid-77", conversation.GetProperty("customerName").GetString());
        Assert.Equal(1, conversation.GetProperty("unreadCount").GetInt32());
        Assert.Equal("ভাই, কাল সিরিয়াল আছে?", conversation.GetProperty("lastMessagePreview").GetString());
        Assert.True(conversation.GetProperty("canReply").GetBoolean());

        var id = conversation.GetProperty("id").GetGuid();
        var messages = await c.Owner.GetFromJsonAsync<JsonElement>($"/api/v1/orgs/{c.OrgId}/conversations/{id}/messages", ct);
        var message = Assert.Single(messages.EnumerateArray());
        Assert.Equal("inbound", message.GetProperty("direction").GetString());
        Assert.Equal("customer", message.GetProperty("senderType").GetString());
    }

    [Fact]
    public async Task Message_still_arrives_when_the_name_lookup_fails()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await ClinicWithPageAsync(factory, ct);
        await PostWebhookAsync(factory, MessengerPayload(PageId, "psid-timeout", "m_t", "hello", DateTimeOffset.UtcNow), ct);
        await RunJobsAsync(factory, ct);

        var conversation = Assert.Single(await ConversationsAsync(c.Owner, c.OrgId, ct));
        Assert.Equal("hello", conversation.GetProperty("lastMessagePreview").GetString());
    }

    [Fact]
    public async Task Echo_of_a_message_sent_from_meta_inbox_is_recorded_as_page_message()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await ClinicWithPageAsync(factory, ct);
        await PostWebhookAsync(factory, MessengerPayload(PageId, "psid-5", "m_in", "hello", DateTimeOffset.UtcNow.AddMinutes(-1)), ct);
        await PostWebhookAsync(factory, MessengerPayload(PageId, "psid-5", "m_echo", "answered in Meta inbox", DateTimeOffset.UtcNow, echo: true), ct);
        await RunJobsAsync(factory, ct);

        var conversation = Assert.Single(await ConversationsAsync(c.Owner, c.OrgId, ct));
        Assert.Equal(1, conversation.GetProperty("unreadCount").GetInt32());
        var messages = (await c.Owner.GetFromJsonAsync<JsonElement>($"/api/v1/orgs/{c.OrgId}/conversations/{conversation.GetProperty("id").GetGuid()}/messages", ct)).EnumerateArray().ToList();
        Assert.Equal(["customer", "page"], messages.Select(m => m.GetProperty("senderType").GetString()).ToList());
    }

    [Fact]
    public async Task Agent_reply_is_sent_once_per_idempotency_key_and_its_echo_is_not_duplicated()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await ClinicWithPageAsync(factory, ct);
        await PostWebhookAsync(factory, MessengerPayload(PageId, "psid-9", "m_q", "fee koto?", DateTimeOffset.UtcNow), ct);
        await RunJobsAsync(factory, ct);
        var id = (await ConversationsAsync(c.Owner, c.OrgId, ct))[0].GetProperty("id").GetGuid();

        async Task<HttpResponseMessage> Reply()
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/orgs/{c.OrgId}/conversations/{id}/messages")
            {
                Content = JsonContent.Create(new { text = "নতুন রোগীর ফি ৮০০ টাকা।" }),
            };
            request.Headers.Add("Idempotency-Key", "reply-1");
            return await c.Owner.SendAsync(request, ct);
        }

        var first = await Reply();
        var second = await Reply();

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        var sent = Assert.Single(factory.Messenger.Sent);
        Assert.Equal(("1001", "page-token-1001-secret", "psid-9"), (sent.PageId, sent.Token, sent.Psid));
        Assert.Equal("sent", (await first.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("deliveryStatus").GetString());
    }

    [Fact]
    public async Task Unread_count_for_the_menu_badge_follows_new_messages_and_reading()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await ClinicWithPageAsync(factory, ct);
        async Task<int> Unread() =>
            (await c.Owner.GetFromJsonAsync<JsonElement>($"/api/v1/orgs/{c.OrgId}/conversations/unread-count", ct)).GetProperty("count").GetInt32();

        Assert.Equal(0, await Unread());
        await PostWebhookAsync(factory, MessengerPayload(PageId, "psid-u1", "m_u1", "hello", DateTimeOffset.UtcNow), ct);
        await PostWebhookAsync(factory, MessengerPayload(PageId, "psid-u2", "m_u2", "hi", DateTimeOffset.UtcNow), ct);
        await RunJobsAsync(factory, ct);
        Assert.Equal(2, await Unread()); // two conversations, not two messages

        var first = (await ConversationsAsync(c.Owner, c.OrgId, ct))[0].GetProperty("id").GetGuid();
        await c.Owner.PostJsonAsync($"/api/v1/orgs/{c.OrgId}/conversations/{first}/read", null, ct);
        Assert.Equal(1, await Unread());
    }

    [Fact]
    public async Task Delivery_and_read_receipts_show_on_the_reply()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await ClinicWithPageAsync(factory, ct);
        await PostWebhookAsync(factory, MessengerPayload(PageId, "psid-r", "m_r", "hello", DateTimeOffset.UtcNow.AddMinutes(-1)), ct);
        await RunJobsAsync(factory, ct);
        var id = (await ConversationsAsync(c.Owner, c.OrgId, ct))[0].GetProperty("id").GetGuid();
        await c.Owner.PostJsonAsync($"/api/v1/orgs/{c.OrgId}/conversations/{id}/messages", new { text = "ji, bolun" }, ct);

        async Task<string?> ReplyReceipt()
        {
            var messages = await c.Owner.GetFromJsonAsync<JsonElement>($"/api/v1/orgs/{c.OrgId}/conversations/{id}/messages", ct);
            var reply = messages.EnumerateArray().Single(m => m.GetProperty("direction").GetString() == "outbound");
            return reply.GetProperty("receipt").ValueKind == JsonValueKind.Null ? null : reply.GetProperty("receipt").GetString();
        }

        string Receipt(string kind) => JsonSerializer.Serialize(new
        {
            @object = "page",
            entry = new[]
            {
                new
                {
                    id = PageId, time = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    messaging = new[]
                    {
                        new Dictionary<string, object>
                        {
                            ["sender"] = new { id = "psid-r" },
                            ["recipient"] = new { id = PageId },
                            [kind] = new { watermark = DateTimeOffset.UtcNow.AddSeconds(5).ToUnixTimeMilliseconds() },
                        },
                    },
                },
            },
        });

        Assert.Null(await ReplyReceipt());
        await PostWebhookAsync(factory, Receipt("delivery"), ct);
        await RunJobsAsync(factory, ct);
        Assert.Equal("delivered", await ReplyReceipt());
        await PostWebhookAsync(factory, Receipt("read"), ct);
        await PostWebhookAsync(factory, Receipt("read"), ct); // Meta retry: stored once
        await RunJobsAsync(factory, ct);
        Assert.Equal("read", await ReplyReceipt());
    }

    [Fact]
    public async Task Reply_outside_the_24_hour_window_is_refused()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await ClinicWithPageAsync(factory, ct);
        await PostWebhookAsync(factory, MessengerPayload(PageId, "psid-old", "m_old", "hello", DateTimeOffset.UtcNow.AddDays(-2)), ct);
        await RunJobsAsync(factory, ct);
        var conversation = (await ConversationsAsync(c.Owner, c.OrgId, ct))[0];
        Assert.False(conversation.GetProperty("canReply").GetBoolean());

        var reply = await c.Owner.PostJsonAsync($"/api/v1/orgs/{c.OrgId}/conversations/{conversation.GetProperty("id").GetGuid()}/messages", new { text = "hi" }, ct);

        Assert.Equal(HttpStatusCode.Conflict, reply.StatusCode);
        Assert.Equal("reply_window_closed", await reply.ProblemCodeAsync(ct));
        Assert.Empty(factory.Messenger.Sent);
    }

    [Fact]
    public async Task Expired_page_token_marks_the_channel_for_reconnect()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await ClinicWithPageAsync(factory, ct);
        await PostWebhookAsync(factory, MessengerPayload(PageId, "psid-3", "m_x", "hello", DateTimeOffset.UtcNow), ct);
        await RunJobsAsync(factory, ct);
        var id = (await ConversationsAsync(c.Owner, c.OrgId, ct))[0].GetProperty("id").GetGuid();
        factory.Messenger.NextSendFailure = SendFailure.InvalidToken;

        var reply = await c.Owner.PostJsonAsync($"/api/v1/orgs/{c.OrgId}/conversations/{id}/messages", new { text = "hi" }, ct);

        Assert.Equal("channel_unavailable", await reply.ProblemCodeAsync(ct));
        var channel = (await c.Owner.GetFromJsonAsync<JsonElement>($"/api/v1/orgs/{c.OrgId}/channels", ct))[0];
        Assert.Equal("token_invalid", channel.GetProperty("status").GetString());
    }

    [Fact]
    public async Task A_page_can_belong_to_only_one_business_and_other_businesses_see_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var a = await ClinicWithPageAsync(factory, ct);
        await PostWebhookAsync(factory, MessengerPayload(PageId, "psid-a", "m_a", "private message", DateTimeOffset.UtcNow), ct);
        await RunJobsAsync(factory, ct);
        var conversationOfA = (await ConversationsAsync(a.Owner, a.OrgId, ct))[0].GetProperty("id").GetGuid();

        using var ownerB = await factory.SignedInClientAsync(NewEmail(), ct);
        var orgB = (await (await ownerB.PostJsonAsync("/api/v1/orgs", new { name = "Other Clinic" }, ct)).Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();

        var steal = await ownerB.PostJsonAsync($"/api/v1/orgs/{orgB}/channels/facebook/connect", new { userAccessToken = "t", pageIds = new[] { PageId } }, ct);
        Assert.Equal(HttpStatusCode.Conflict, steal.StatusCode);
        Assert.Equal("page_connected_elsewhere", await steal.ProblemCodeAsync(ct));

        Assert.Empty(await ConversationsAsync(ownerB, orgB, ct));
        Assert.Equal(HttpStatusCode.NotFound, (await ownerB.GetAsync(new Uri($"/api/v1/orgs/{orgB}/conversations/{conversationOfA}/messages", UriKind.Relative), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await ownerB.PostJsonAsync($"/api/v1/orgs/{orgB}/conversations/{conversationOfA}/messages", new { text = "x" }, ct)).StatusCode);
    }

    [Fact]
    public async Task Messages_for_unknown_or_disconnected_pages_are_ignored()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await ClinicWithPageAsync(factory, ct);
        var channelId = (await c.Owner.GetFromJsonAsync<JsonElement>($"/api/v1/orgs/{c.OrgId}/channels", ct))[0].GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await c.Owner.DeleteAsync(new Uri($"/api/v1/orgs/{c.OrgId}/channels/{channelId}", UriKind.Relative), ct)).StatusCode);

        await PostWebhookAsync(factory, MessengerPayload(PageId, "psid-1", "m_after_disconnect", "hi", DateTimeOffset.UtcNow), ct);
        await PostWebhookAsync(factory, MessengerPayload("9999", "psid-1", "m_unknown_page", "hi", DateTimeOffset.UtcNow), ct);
        await RunJobsAsync(factory, ct);

        Assert.Empty(await ConversationsAsync(c.Owner, c.OrgId, ct));
        Assert.Equal(0, (await c.Owner.GetFromJsonAsync<JsonElement>($"/api/v1/orgs/{c.OrgId}/channels", ct)).GetArrayLength());
        await using var scope = factory.Services.CreateAsyncScope();
        var statuses = await scope.ServiceProvider.GetRequiredService<AppDbContext>().InboundWebhookEvents.Select(e => e.Status).ToListAsync(ct);
        Assert.All(statuses, s => Assert.Equal(MSI.AI.BusinessAssistant.Domain.Platform.WebhookEventStatus.Ignored, s));
    }

    [Fact]
    public async Task Viewer_reads_the_inbox_but_cannot_reply_and_agents_assign_themselves()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await ClinicWithPageAsync(factory, ct);
        await PostWebhookAsync(factory, MessengerPayload(PageId, "psid-v", "m_v", "hello", DateTimeOffset.UtcNow), ct);
        await RunJobsAsync(factory, ct);
        var id = (await ConversationsAsync(c.Owner, c.OrgId, ct))[0].GetProperty("id").GetGuid();

        var viewerEmail = NewEmail();
        var agentEmail = NewEmail();
        using var viewer = await factory.SignedInClientAsync(viewerEmail, ct);
        using var agent = await factory.SignedInClientAsync(agentEmail, ct);
        Guid agentMemberId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            scope.ServiceProvider.GetRequiredService<ITenantContext>().Set(c.OrgId, OrganizationRole.Owner);
            var viewerId = await db.Users.Where(u => u.Email == viewerEmail).Select(u => u.Id).SingleAsync(ct);
            var agentId = await db.Users.Where(u => u.Email == agentEmail).Select(u => u.Id).SingleAsync(ct);
            var agentMember = OrganizationMember.Create(c.OrgId, agentId, OrganizationRole.Agent, DateTimeOffset.UtcNow);
            db.OrganizationMembers.AddRange(OrganizationMember.Create(c.OrgId, viewerId, OrganizationRole.Viewer, DateTimeOffset.UtcNow), agentMember);
            await db.SaveChangesAsync(ct);
            agentMemberId = agentMember.Id;
        }

        Assert.Single(await ConversationsAsync(viewer, c.OrgId, ct));
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostJsonAsync($"/api/v1/orgs/{c.OrgId}/conversations/{id}/messages", new { text = "x" }, ct)).StatusCode);

        var assign = await agent.PostJsonAsync($"/api/v1/orgs/{c.OrgId}/conversations/{id}/assign", new { memberId = agentMemberId }, ct);
        Assert.Equal(HttpStatusCode.OK, assign.StatusCode);
        Assert.Equal(agentMemberId, (await assign.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("assignedMemberId").GetGuid());
        var mine = await agent.GetFromJsonAsync<JsonElement>($"/api/v1/orgs/{c.OrgId}/conversations?mine=true", ct);
        Assert.Equal(1, mine.GetArrayLength());

        var read = await agent.PostJsonAsync($"/api/v1/orgs/{c.OrgId}/conversations/{id}/read", null, ct);
        Assert.Equal(HttpStatusCode.NoContent, read.StatusCode);
        Assert.Equal(0, (await ConversationsAsync(agent, c.OrgId, ct))[0].GetProperty("unreadCount").GetInt32());
    }
}
