using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Domain.AiAgents;
using MSI.AI.BusinessAssistant.Domain.Healthcare;
using MSI.AI.BusinessAssistant.Domain.Messaging;
using MSI.AI.BusinessAssistant.Domain.Organizations;
using MSI.AI.BusinessAssistant.Infrastructure.Jobs;
using MSI.AI.BusinessAssistant.Infrastructure.Persistence;

namespace MSI.AI.BusinessAssistant.IntegrationTests.AiAgents;

/// <summary>
/// The AI reply pipeline end to end: signed webhook → job → (scripted) model with real tools → checks → Messenger.
/// The model is fake; everything else (booking, limits, safety, database) is real.
/// </summary>
public sealed class AiReplyTests(PostgresFixture postgres)
{
    private const string PageId = "1001";

    private static readonly string[] RefundKeyword = ["refund"];

    private sealed record Clinic(HttpClient Owner, Guid OrgId, Guid DoctorId, Guid SessionId, DateOnly Date);

    private static DateOnly DhakaTomorrow() =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Dhaka")).DateTime).AddDays(1);

    private static async Task<Guid> IdOf(HttpResponseMessage response, CancellationToken ct)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(ct)}");
        return (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
    }

    /// <summary>Clinic with a doctor, a session tomorrow (fees 800/500/300), a connected Page and the AI switched on.</summary>
    private static async Task<Clinic> ClinicWithAiAsync(TestApiFactory factory, CancellationToken ct, bool enableAi = true,
        string bookingMode = "instant")
    {
        var owner = await factory.SignedInClientAsync($"owner-{Guid.NewGuid():N}@example.com", ct);
        var orgId = await IdOf(await owner.PostJsonAsync("/api/v1/orgs", new { name = "Smile Dental" }, ct), ct);
        var locationId = await IdOf(await owner.PostJsonAsync($"/api/v1/orgs/{orgId}/clinic/locations",
            new { name = "Dhanmondi chamber", address = "Road 27, Dhanmondi" }, ct), ct);
        var doctorId = await IdOf(await owner.PostJsonAsync($"/api/v1/orgs/{orgId}/clinic/doctors",
            new { name = "Dr. Karim", title = "Dental Surgeon", specialty = "Dentistry" }, ct), ct);
        var date = DhakaTomorrow();
        var schedule = await owner.PostJsonAsync($"/api/v1/orgs/{orgId}/clinic/doctors/{doctorId}/schedules", new
        {
            locationId, weekday = (int)date.DayOfWeek, startTime = "17:00", endTime = "21:00", serialCapacity = 20,
            feeNew = 800, feeFollowUp = 500, feeReport = 300, validFrom = date.AddDays(-7).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        }, ct);
        Assert.True(schedule.IsSuccessStatusCode);
        var sessions = await owner.GetFromJsonAsync<JsonElement>(
            $"/api/v1/orgs/{orgId}/clinic/sessions?from={date:yyyy-MM-dd}", ct);
        var sessionId = sessions[0].GetProperty("id").GetGuid();

        Assert.True((await owner.PostJsonAsync($"/api/v1/orgs/{orgId}/channels/facebook/connect",
            new { userAccessToken = "short-token", pageIds = new[] { PageId } }, ct)).IsSuccessStatusCode);
        var agent = await owner.PutAsJsonAsync($"/api/v1/orgs/{orgId}/ai/agent", new
        {
            name = "Smile Assistant", isEnabled = enableAi, tone = "friendly", languageMode = "auto",
            customInstructions = (string?)null, greetingMessage = (string?)null, clinicInfo = "Parking on Road 27.",
            handoffKeywords = RefundKeyword, businessHours = Array.Empty<object>(),
            outsideHoursBehavior = "reply_normally", modelTier = "standard", bookingMode,
        }, ct);
        Assert.True(agent.IsSuccessStatusCode);
        return new Clinic(owner, orgId, doctorId, sessionId, date);
    }

    private static async Task CustomerSaysAsync(TestApiFactory factory, string text, CancellationToken ct, string psid = "psid-1")
    {
        var at = DateTimeOffset.UtcNow;
        var body = JsonSerializer.Serialize(new
        {
            @object = "page",
            entry = new[]
            {
                new
                {
                    id = PageId, time = at.ToUnixTimeMilliseconds(),
                    messaging = new[]
                    {
                        new { sender = new { id = psid }, recipient = new { id = PageId }, timestamp = at.ToUnixTimeMilliseconds(),
                              message = new { mid = $"m_{Guid.NewGuid():N}", text } },
                    },
                },
            },
        });
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/webhooks/meta") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        request.Headers.Add("X-Hub-Signature-256", "sha256=" + Convert.ToHexStringLower(
            HMACSHA256.HashData(Encoding.UTF8.GetBytes(TestApiFactory.MetaAppSecret), Encoding.UTF8.GetBytes(body))));
        Assert.True((await client.SendAsync(request, ct)).IsSuccessStatusCode);

        var runner = factory.Services.GetRequiredService<JobRunner>();
        while (await runner.RunDueJobsAsync(ct) > 0)
        {
        }

        // A failing job would retry later and hide the real error behind a confusing assertion: surface it here.
        await using var scope = factory.Services.CreateAsyncScope();
        var errors = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Jobs
            .Where(j => j.LastError != null).Select(j => j.Type + ": " + j.LastError).ToListAsync(ct);
        Assert.Empty(errors);
    }

    private static async Task<T> InTenantAsync<T>(TestApiFactory factory, Guid orgId, Func<AppDbContext, Task<T>> query)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ITenantContext>().Set(orgId, OrganizationRole.Owner);
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static string LastSent(TestApiFactory factory) => factory.Messenger.Sent.Last().Text;

    [Fact]
    public async Task Ai_books_a_serial_with_real_tools_and_replies_with_the_booking_code()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await ClinicWithAiAsync(factory, ct);
        factory.Model.Script = messages => ScriptedChatClient.ToolResults(messages) switch
        {
            0 => ScriptedChatClient.CallTool("get_available_sessions", new { doctorId = c.DoctorId }),
            1 => ScriptedChatClient.CallTool("book_serial", new
            {
                sessionId = c.SessionId, patientName = "Rahima Begum", patientPhone = "01812345678", visitType = "new",
            }),
            _ => ScriptedChatClient.LastToolResult(messages) is { } r
                ? ScriptedChatClient.Reply($"আপনার সিরিয়াল {r.GetProperty("serialNo").GetInt32()} নিশ্চিত হয়েছে। বুকিং কোড {r.GetProperty("bookingCode").GetString()}, ফি {r.GetProperty("fee").GetDecimal():0} টাকা।")
                : ScriptedChatClient.Reply("?"),
        };

        await CustomerSaysAsync(factory, "kal Dr. Karim er serial chai, Rahima Begum, 01812345678, notun rogi", ct);

        var appointment = await InTenantAsync(factory, c.OrgId, db => db.Appointments.SingleAsync(ct));
        Assert.Equal(AppointmentSource.Ai, appointment.Source);
        Assert.NotNull(appointment.CustomerIdentityId);
        Assert.Equal("+8801812345678", appointment.PatientPhone);
        Assert.Contains(appointment.BookingCode, LastSent(factory), StringComparison.Ordinal);
        Assert.Contains("800", LastSent(factory), StringComparison.Ordinal);

        var run = await InTenantAsync(factory, c.OrgId, db => db.AiRuns.SingleAsync(ct));
        Assert.Equal(AiRunOutcome.Replied, run.Outcome);
        Assert.Equal(2, run.ToolCallCount);
        Assert.True(run.EstimatedCostUsd > 0);
        var reply = await InTenantAsync(factory, c.OrgId, db => db.Messages.SingleAsync(m => m.SenderType == MessageSender.Ai, ct));
        Assert.Equal(run.Id, reply.AiRunId);
        Assert.Equal(DeliveryStatus.Sent, reply.DeliveryStatus);
    }

    [Fact]
    public async Task Emergency_gets_the_fixed_message_and_a_human_without_calling_the_model()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await ClinicWithAiAsync(factory, ct);

        await CustomerSaysAsync(factory, "দাঁত তোলার পর থেকে রক্ত পড়ছে, থামছে না", ct);

        Assert.Equal(0, factory.Model.Calls);
        Assert.Contains("৯৯৯", LastSent(factory), StringComparison.Ordinal);
        var conversation = await InTenantAsync(factory, c.OrgId, db => db.Conversations.SingleAsync(ct));
        Assert.Equal(HandlingMode.Human, conversation.HandlingMode);
        Assert.Equal("emergency", conversation.HandoffReason);
    }

    [Fact]
    public async Task Invented_fee_is_blocked_and_the_conversation_goes_to_staff()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await ClinicWithAiAsync(factory, ct);
        factory.Model.Script = _ => ScriptedChatClient.Reply("রুট ক্যানেলের খরচ ১৫০০০ টাকা।"); // no tool was called

        await CustomerSaysAsync(factory, "root canal er khoroch koto?", ct);

        Assert.DoesNotContain("১৫০০০", LastSent(factory), StringComparison.Ordinal);
        var run = await InTenantAsync(factory, c.OrgId, db => db.AiRuns.Where(r => r.Model != "none").SingleAsync(ct));
        Assert.Equal(AiRunOutcome.BlockedByCheck, run.Outcome);
        Assert.Equal("output_check", run.ErrorCode);
        Assert.Equal("output_check", (await InTenantAsync(factory, c.OrgId, db => db.Conversations.SingleAsync(ct))).HandoffReason);
    }

    [Fact]
    public async Task Medicine_advice_from_the_model_is_never_sent()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await ClinicWithAiAsync(factory, ct);
        factory.Model.Script = _ => ScriptedChatClient.Reply("ব্যথার জন্য নাপা খান, দিনে তিন বার।");

        await CustomerSaysAsync(factory, "dat betha korche ki khabo?", ct);

        Assert.DoesNotContain("নাপা", LastSent(factory), StringComparison.Ordinal);
        Assert.Equal("medical_question", (await InTenantAsync(factory, c.OrgId, db => db.Conversations.SingleAsync(ct))).HandoffReason);
    }

    [Fact]
    public async Task Customer_cannot_cancel_someone_elses_booking_through_the_ai()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await ClinicWithAiAsync(factory, ct);
        var staffBooking = await c.Owner.PostJsonAsync($"/api/v1/orgs/{c.OrgId}/appointments", new
        {
            sessionId = c.SessionId, patientName = "Other Patient", patientPhone = "01912345678", visitType = "new", walkIn = false,
        }, ct);
        var code = (await staffBooking.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("bookingCode").GetString()!;
        factory.Model.Script = messages => ScriptedChatClient.ToolResults(messages) == 0
            ? ScriptedChatClient.CallTool("cancel_appointment", new { bookingCode = code })
            : ScriptedChatClient.Reply("দুঃখিত, এই বুকিংটি খুঁজে পাইনি।");

        await CustomerSaysAsync(factory, $"{code} cancel koren", ct);

        var appointment = await InTenantAsync(factory, c.OrgId, db => db.Appointments.SingleAsync(ct));
        Assert.Equal(AppointmentStatus.Booked, appointment.Status);
    }

    [Fact]
    public async Task Ai_stays_silent_when_switched_off_or_after_staff_take_over()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await ClinicWithAiAsync(factory, ct);
        await CustomerSaysAsync(factory, "hello", ct);
        Assert.Equal(1, factory.Model.Calls);

        var conversationId = await InTenantAsync(factory, c.OrgId, db => db.Conversations.Select(x => x.Id).SingleAsync(ct));
        Assert.True((await c.Owner.PostJsonAsync($"/api/v1/orgs/{c.OrgId}/conversations/{conversationId}/takeover", null, ct)).IsSuccessStatusCode);
        await CustomerSaysAsync(factory, "are you there?", ct);
        Assert.Equal(1, factory.Model.Calls);

        Assert.True((await c.Owner.PostJsonAsync($"/api/v1/orgs/{c.OrgId}/conversations/{conversationId}/return-to-ai", null, ct)).IsSuccessStatusCode);
        await CustomerSaysAsync(factory, "serial?", ct);
        Assert.Equal(2, factory.Model.Calls);
    }

    [Fact]
    public async Task New_conversations_stay_with_humans_when_the_ai_is_off()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await ClinicWithAiAsync(factory, ct, enableAi: false);

        await CustomerSaysAsync(factory, "hello", ct);

        Assert.Equal(0, factory.Model.Calls);
        Assert.Empty(factory.Messenger.Sent);
        Assert.Equal(HandlingMode.Human, (await InTenantAsync(factory, c.OrgId, db => db.Conversations.SingleAsync(ct))).HandlingMode);
    }

    [Fact]
    public async Task Reaching_the_monthly_limit_hands_over_instead_of_calling_the_model()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await ClinicWithAiAsync(factory, ct);
        await InTenantAsync(factory, c.OrgId, db => db.Database.ExecuteSqlAsync($"""
            INSERT INTO ai_usage_monthly (id, organization_id, month, replies, test_messages, cost_usd, created_at, updated_at)
            VALUES ({Guid.NewGuid()}, {c.OrgId}, {AiUsageMonthly.MonthOf(DateTimeOffset.UtcNow)}, 200, 0, 0, now(), now())
            """, ct));

        await CustomerSaysAsync(factory, "serial ache?", ct);

        Assert.Equal(0, factory.Model.Calls);
        Assert.Equal("limit_reached", (await InTenantAsync(factory, c.OrgId, db => db.Conversations.SingleAsync(ct))).HandoffReason);
    }

    [Fact]
    public async Task Provider_failure_hands_over_and_is_recorded()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await ClinicWithAiAsync(factory, ct);
        factory.Model.Script = _ => throw new HttpRequestException("provider down");

        await CustomerSaysAsync(factory, "fee koto?", ct);

        var run = await InTenantAsync(factory, c.OrgId, db => db.AiRuns.Where(r => r.Model != "none").SingleAsync(ct));
        Assert.Equal(AiRunOutcome.Failed, run.Outcome);
        Assert.Equal("ai_error", (await InTenantAsync(factory, c.OrgId, db => db.Conversations.SingleAsync(ct))).HandoffReason);
        Assert.Single(factory.Messenger.Sent); // the polite handoff message, once
    }

    [Fact]
    public async Task Test_console_uses_real_data_but_never_books_or_sends()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await ClinicWithAiAsync(factory, ct, enableAi: false); // owners test before switching the AI on
        factory.Model.Script = messages => ScriptedChatClient.ToolResults(messages) switch
        {
            0 => ScriptedChatClient.CallTool("book_serial", new
            {
                sessionId = c.SessionId, patientName = "Test Patient", patientPhone = "01712345678", visitType = "new",
            }),
            _ => ScriptedChatClient.LastToolResult(messages) is { } r
                ? ScriptedChatClient.Reply($"সিরিয়াল {r.GetProperty("serialNo").GetInt32()}, কোড {r.GetProperty("bookingCode").GetString()}, ফি {r.GetProperty("fee").GetDecimal():0} টাকা।")
                : ScriptedChatClient.Reply("?"),
        };

        var response = await c.Owner.PostJsonAsync($"/api/v1/orgs/{c.OrgId}/ai/test", new
        {
            messages = new[] { new { role = "customer", text = "kal serial chai, Test Patient 01712345678" } },
        }, ct);

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(ct));
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Contains("TEST01", body.GetProperty("reply").GetString(), StringComparison.Ordinal);
        Assert.Contains("800", body.GetProperty("reply").GetString(), StringComparison.Ordinal);
        Assert.Equal("replied", body.GetProperty("outcome").GetString());
        Assert.Equal(0, await InTenantAsync(factory, c.OrgId, db => db.Appointments.CountAsync(ct))); // nothing booked
        Assert.Empty(factory.Messenger.Sent);                                                          // nothing sent
        var run = await InTenantAsync(factory, c.OrgId, db => db.AiRuns.SingleAsync(ct));
        Assert.True(run.IsTest);
        var usage = await c.Owner.GetFromJsonAsync<JsonElement>($"/api/v1/orgs/{c.OrgId}/ai/usage", ct);
        Assert.Equal(1, usage.GetProperty("testMessages").GetInt32());
        Assert.Equal(0, usage.GetProperty("replies").GetInt32());
    }

    [Fact]
    public async Task Test_console_runs_the_same_safety_checks()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await ClinicWithAiAsync(factory, ct);

        var response = await c.Owner.PostJsonAsync($"/api/v1/orgs/{c.OrgId}/ai/test", new
        {
            messages = new[] { new { role = "customer", text = "baba ojnan hoye geche, ki korbo?" } },
        }, ct);

        var body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal("emergency", body.GetProperty("handoffReason").GetString());
        Assert.Contains("999", body.GetProperty("reply").GetString(), StringComparison.Ordinal);
        Assert.Equal(0, factory.Model.Calls);
    }

    [Fact]
    public async Task Request_mode_clinics_get_the_booking_forwarded_to_staff()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await ClinicWithAiAsync(factory, ct, bookingMode: "request");
        factory.Model.Script = messages => ScriptedChatClient.ToolResults(messages) == 0
            ? ScriptedChatClient.CallTool("book_serial", new
            {
                sessionId = c.SessionId, patientName = "Rahim", patientPhone = "01712345678", visitType = "new",
            })
            : ScriptedChatClient.Reply("ধন্যবাদ, আপনার অনুরোধ ক্লিনিকে পাঠানো হয়েছে।");

        await CustomerSaysAsync(factory, "serial chai", ct);

        Assert.Equal(0, await InTenantAsync(factory, c.OrgId, db => db.Appointments.CountAsync(ct)));
        var conversation = await InTenantAsync(factory, c.OrgId, db => db.Conversations.SingleAsync(ct));
        Assert.Equal(HandlingMode.Human, conversation.HandlingMode);
        Assert.Equal("booking_request", conversation.HandoffReason);
    }
}
