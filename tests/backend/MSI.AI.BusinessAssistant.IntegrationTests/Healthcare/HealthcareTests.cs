using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Domain.Organizations;
using MSI.AI.BusinessAssistant.Infrastructure.Persistence;

namespace MSI.AI.BusinessAssistant.IntegrationTests.Healthcare;

/// <summary>Healthcare pack through the real API over PostgreSQL (setup → sessions → serial booking → queue).</summary>
public sealed class HealthcareTests(PostgresFixture postgres)
{
    private static string NewEmail() => $"user-{Guid.NewGuid():N}@example.com";

    /// <summary>"Today" in the clinic's time zone (organizations default to Asia/Dhaka).</summary>
    private static DateOnly DhakaToday() =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Dhaka")).DateTime);

    private static string D(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private sealed record Clinic(HttpClient Owner, Guid OrgId, Guid LocationId, Guid DoctorId);

    private static async Task<Guid> IdOf(HttpResponseMessage response, CancellationToken ct)
    {
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(ct)}");
        return (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
    }

    /// <summary>Owner, clinic, one chamber and one doctor.</summary>
    private static async Task<Clinic> SetUpClinicAsync(TestApiFactory factory, CancellationToken ct)
    {
        var owner = await factory.SignedInClientAsync(NewEmail(), ct);
        var orgId = await IdOf(await owner.PostJsonAsync("/api/v1/orgs", new { name = "Smile Dental" }, ct), ct);
        var locationId = await IdOf(await owner.PostJsonAsync($"/api/v1/orgs/{orgId}/clinic/locations",
            new { name = "Dhanmondi chamber", address = "Road 27, Dhanmondi", phone = "01712345678" }, ct), ct);
        var doctorId = await IdOf(await owner.PostJsonAsync($"/api/v1/orgs/{orgId}/clinic/doctors",
            new { name = "Dr. Karim", title = "Dental Surgeon", qualifications = "BDS" }, ct), ct);
        return new Clinic(owner, orgId, locationId, doctorId);
    }

    private static async Task<HttpResponseMessage> AddScheduleAsync(Clinic c, DateOnly forDate, CancellationToken ct,
        string start = "17:00", string end = "21:00", int capacity = 20, DateOnly? validFrom = null) =>
        await c.Owner.PostJsonAsync($"/api/v1/orgs/{c.OrgId}/clinic/doctors/{c.DoctorId}/schedules", new
        {
            locationId = c.LocationId,
            weekday = (int)forDate.DayOfWeek,
            startTime = start,
            endTime = end,
            serialCapacity = capacity,
            feeNew = 800,
            feeFollowUp = 500,
            feeReport = 300,
            validFrom = D(validFrom ?? forDate.AddDays(-14)),
        }, ct);

    private static async Task<JsonElement[]> SessionsAsync(HttpClient client, Guid orgId, DateOnly date, CancellationToken ct) =>
        [.. (await client.GetFromJsonAsync<JsonElement>($"/api/v1/orgs/{orgId}/clinic/sessions?from={D(date)}", ct)).EnumerateArray()];

    private static async Task<HttpResponseMessage> BookAsync(HttpClient client, Guid orgId, Guid sessionId, CancellationToken ct,
        string name = "Rahima Begum", string phone = "01812345678", bool walkIn = false, string visitType = "new") =>
        await client.PostJsonAsync($"/api/v1/orgs/{orgId}/appointments",
            new { sessionId, patientName = name, patientPhone = phone, patientAge = 34, visitType, walkIn }, ct);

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
    public async Task Setup_then_book_then_run_the_queue()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await SetUpClinicAsync(factory, ct);
        var date = DhakaToday().AddDays(7);
        Assert.True((await AddScheduleAsync(c, date, ct, capacity: 15)).IsSuccessStatusCode);

        var session = Assert.Single(await SessionsAsync(c.Owner, c.OrgId, date, ct));
        Assert.Equal("17:00", session.GetProperty("startTime").GetString());
        Assert.Equal(15, session.GetProperty("free").GetInt32());
        Assert.Equal("Dr. Karim", session.GetProperty("doctorName").GetString());
        var sessionId = session.GetProperty("id").GetGuid();

        var booked = await BookAsync(c.Owner, c.OrgId, sessionId, ct, visitType: "follow_up");
        Assert.Equal(HttpStatusCode.Created, booked.StatusCode);
        var appointment = await booked.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal(1, appointment.GetProperty("serialNo").GetInt32());
        Assert.Equal(500m, appointment.GetProperty("fee").GetDecimal());
        Assert.Equal("+8801812345678", appointment.GetProperty("patientPhone").GetString());
        Assert.Matches("^[0-9A-Z]{6}$", appointment.GetProperty("bookingCode").GetString()!);
        var id = appointment.GetProperty("id").GetGuid();

        Assert.Equal(14, (await SessionsAsync(c.Owner, c.OrgId, date, ct))[0].GetProperty("free").GetInt32());

        Assert.Equal(HttpStatusCode.OK, (await c.Owner.PostJsonAsync($"/api/v1/orgs/{c.OrgId}/appointments/{id}/arrived", null, ct)).StatusCode);
        var seen = await c.Owner.PostJsonAsync($"/api/v1/orgs/{c.OrgId}/appointments/{id}/seen", null, ct);
        Assert.Equal("seen", (await seen.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("status").GetString());

        var cancelSeen = await c.Owner.PostJsonAsync($"/api/v1/orgs/{c.OrgId}/appointments/{id}/cancel", new { reason = "x" }, ct);
        Assert.Equal(HttpStatusCode.Conflict, cancelSeen.StatusCode);
        Assert.Equal("invalid_status", await cancelSeen.ProblemCodeAsync(ct));

        var queue = await c.Owner.GetFromJsonAsync<JsonElement>($"/api/v1/orgs/{c.OrgId}/appointments?date={D(date)}", ct);
        Assert.Equal(1, queue.GetArrayLength());
    }

    [Fact]
    public async Task Concurrent_bookings_never_exceed_capacity_and_serials_are_unique()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await SetUpClinicAsync(factory, ct);
        var date = DhakaToday().AddDays(3);
        await AddScheduleAsync(c, date, ct, capacity: 3);
        var sessionId = (await SessionsAsync(c.Owner, c.OrgId, date, ct))[0].GetProperty("id").GetGuid();

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(i =>
            BookAsync(c.Owner, c.OrgId, sessionId, ct, name: $"Patient {i}")));

        Assert.Equal(3, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(7, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        var serials = new List<int>();
        foreach (var r in responses.Where(r => r.StatusCode == HttpStatusCode.Created))
        {
            serials.Add((await r.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("serialNo").GetInt32());
        }

        Assert.Equal([1, 2, 3], serials.Order().ToList());
        var full = responses.First(r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal("session_full", await full.ProblemCodeAsync(ct));
    }

    [Fact]
    public async Task Cancelling_frees_the_seat_but_serial_numbers_are_not_reused()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await SetUpClinicAsync(factory, ct);
        var date = DhakaToday().AddDays(5);
        await AddScheduleAsync(c, date, ct, capacity: 1);
        var sessionId = (await SessionsAsync(c.Owner, c.OrgId, date, ct))[0].GetProperty("id").GetGuid();

        var first = await IdOf(await BookAsync(c.Owner, c.OrgId, sessionId, ct), ct);
        Assert.Equal(HttpStatusCode.Conflict, (await BookAsync(c.Owner, c.OrgId, sessionId, ct, name: "Second")).StatusCode);

        var cancel = await c.Owner.PostJsonAsync($"/api/v1/orgs/{c.OrgId}/appointments/{first}/cancel", new { reason = "Patient called" }, ct);
        Assert.Equal("cancelled", (await cancel.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("status").GetString());

        var second = await BookAsync(c.Owner, c.OrgId, sessionId, ct, name: "Second");
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        Assert.Equal(2, (await second.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("serialNo").GetInt32());
    }

    [Fact]
    public async Task Reschedule_moves_to_the_new_session_and_frees_the_old_seat()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await SetUpClinicAsync(factory, ct);
        var date = DhakaToday().AddDays(4);
        await AddScheduleAsync(c, date, ct, start: "10:00", end: "13:00", capacity: 5);
        await AddScheduleAsync(c, date, ct, start: "17:00", end: "21:00", capacity: 5);
        var sessions = await SessionsAsync(c.Owner, c.OrgId, date, ct);
        var morning = sessions.Single(s => s.GetProperty("startTime").GetString() == "10:00").GetProperty("id").GetGuid();
        var evening = sessions.Single(s => s.GetProperty("startTime").GetString() == "17:00").GetProperty("id").GetGuid();

        var id = await IdOf(await BookAsync(c.Owner, c.OrgId, morning, ct), ct);
        var moved = await c.Owner.PostJsonAsync($"/api/v1/orgs/{c.OrgId}/appointments/{id}/reschedule", new { sessionId = evening }, ct);

        Assert.Equal(HttpStatusCode.OK, moved.StatusCode);
        var body = await moved.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal(evening, body.GetProperty("sessionId").GetGuid());
        Assert.Equal("17:00", body.GetProperty("startTime").GetString());
        var after = await SessionsAsync(c.Owner, c.OrgId, date, ct);
        Assert.Equal(5, after.Single(s => s.GetProperty("id").GetGuid() == morning).GetProperty("free").GetInt32());
        Assert.Equal(4, after.Single(s => s.GetProperty("id").GetGuid() == evening).GetProperty("free").GetInt32());
    }

    [Fact]
    public async Task Closed_day_blocks_booking_and_removing_it_opens_the_session_again()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await SetUpClinicAsync(factory, ct);
        var date = DhakaToday().AddDays(6);
        await AddScheduleAsync(c, date, ct);
        Assert.Equal("open", (await SessionsAsync(c.Owner, c.OrgId, date, ct))[0].GetProperty("status").GetString());

        var created = await c.Owner.PostJsonAsync($"/api/v1/orgs/{c.OrgId}/clinic/overrides",
            new { doctorId = c.DoctorId, date = D(date), kind = "closed", note = "Doctor on leave" }, ct);
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var overrideId = (await created.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("override").GetProperty("id").GetGuid();

        var session = (await SessionsAsync(c.Owner, c.OrgId, date, ct))[0];
        Assert.Equal("closed", session.GetProperty("status").GetString());
        var blocked = await BookAsync(c.Owner, c.OrgId, session.GetProperty("id").GetGuid(), ct);
        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Equal("session_closed", await blocked.ProblemCodeAsync(ct));

        Assert.Equal(HttpStatusCode.OK, (await c.Owner.DeleteAsync(new Uri($"/api/v1/orgs/{c.OrgId}/clinic/overrides/{overrideId}", UriKind.Relative), ct)).StatusCode);
        Assert.Equal("open", (await SessionsAsync(c.Owner, c.OrgId, date, ct))[0].GetProperty("status").GetString());
    }

    [Fact]
    public async Task Changed_hours_override_replaces_time_and_capacity_for_that_date()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await SetUpClinicAsync(factory, ct);
        var date = DhakaToday().AddDays(8);
        await AddScheduleAsync(c, date, ct);

        await c.Owner.PostJsonAsync($"/api/v1/orgs/{c.OrgId}/clinic/overrides",
            new { doctorId = c.DoctorId, date = D(date), kind = "changed", startTime = "10:00", endTime = "12:00", serialCapacity = 6 }, ct);

        var session = Assert.Single(await SessionsAsync(c.Owner, c.OrgId, date, ct));
        Assert.Equal("10:00", session.GetProperty("startTime").GetString());
        Assert.Equal(6, session.GetProperty("capacity").GetInt32());
    }

    [Fact]
    public async Task Overlapping_schedule_for_the_same_doctor_is_rejected()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await SetUpClinicAsync(factory, ct);
        var date = DhakaToday().AddDays(2);
        await AddScheduleAsync(c, date, ct, start: "17:00", end: "21:00");

        var overlap = await AddScheduleAsync(c, date, ct, start: "20:00", end: "22:00");

        Assert.Equal(HttpStatusCode.Conflict, overlap.StatusCode);
        Assert.Equal("schedule_overlap", await overlap.ProblemCodeAsync(ct));
    }

    [Fact]
    public async Task Booking_rules_phone_walk_in_today_only_and_no_past_sessions()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await SetUpClinicAsync(factory, ct);
        var future = DhakaToday().AddDays(3);
        var yesterday = DhakaToday().AddDays(-1);
        await AddScheduleAsync(c, future, ct);
        await AddScheduleAsync(c, yesterday, ct, start: "08:00", end: "09:00", validFrom: yesterday.AddDays(-7));
        var futureSession = (await SessionsAsync(c.Owner, c.OrgId, future, ct))[0].GetProperty("id").GetGuid();
        var pastSession = (await SessionsAsync(c.Owner, c.OrgId, yesterday, ct)).Single(s => s.GetProperty("startTime").GetString() == "08:00").GetProperty("id").GetGuid();

        var badPhone = await BookAsync(c.Owner, c.OrgId, futureSession, ct, phone: "12345");
        Assert.Equal(HttpStatusCode.BadRequest, badPhone.StatusCode);

        var walkIn = await BookAsync(c.Owner, c.OrgId, futureSession, ct, walkIn: true);
        Assert.Equal("walk_in_today_only", await walkIn.ProblemCodeAsync(ct));

        var past = await BookAsync(c.Owner, c.OrgId, pastSession, ct);
        Assert.Equal("session_in_past", await past.ProblemCodeAsync(ct));
    }

    [Fact]
    public async Task Role_matrix_viewer_reads_agent_books_admin_sets_up()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var c = await SetUpClinicAsync(factory, ct);
        var date = DhakaToday().AddDays(3);
        await AddScheduleAsync(c, date, ct);
        var viewerEmail = NewEmail();
        var agentEmail = NewEmail();
        using var viewer = await factory.SignedInClientAsync(viewerEmail, ct);
        using var agent = await factory.SignedInClientAsync(agentEmail, ct);
        await AddMemberAsync(factory, c.OrgId, viewerEmail, OrganizationRole.Viewer, ct);
        await AddMemberAsync(factory, c.OrgId, agentEmail, OrganizationRole.Agent, ct);

        var sessionId = (await SessionsAsync(viewer, c.OrgId, date, ct))[0].GetProperty("id").GetGuid(); // viewer can read
        Assert.Equal(HttpStatusCode.Forbidden, (await BookAsync(viewer, c.OrgId, sessionId, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await BookAsync(agent, c.OrgId, sessionId, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await agent.PostJsonAsync($"/api/v1/orgs/{c.OrgId}/clinic/doctors", new { name = "Dr. X" }, ct)).StatusCode);
    }

    [Fact]
    public async Task Another_clinic_cannot_see_or_book_into_this_clinic()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = await TestApiFactory.CreateMigratedAsync(postgres, ct);
        var a = await SetUpClinicAsync(factory, ct);
        var b = await SetUpClinicAsync(factory, ct);
        var date = DhakaToday().AddDays(3);
        await AddScheduleAsync(a, date, ct);
        var sessionOfA = (await SessionsAsync(a.Owner, a.OrgId, date, ct))[0].GetProperty("id").GetGuid();
        var appointmentOfA = await IdOf(await BookAsync(a.Owner, a.OrgId, sessionOfA, ct), ct);

        // B uses its own org route with A's ids: the tenant filter hides A's rows.
        var book = await BookAsync(b.Owner, b.OrgId, sessionOfA, ct);
        Assert.Equal(HttpStatusCode.NotFound, book.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Owner.GetAsync(new Uri($"/api/v1/orgs/{b.OrgId}/appointments/{appointmentOfA}", UriKind.Relative), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await b.Owner.PostJsonAsync($"/api/v1/orgs/{b.OrgId}/appointments/{appointmentOfA}/cancel", new { }, ct)).StatusCode);
        Assert.Empty(await SessionsAsync(b.Owner, b.OrgId, date, ct));

        // B using A's org route: not a member → 404.
        Assert.Equal(HttpStatusCode.NotFound, (await b.Owner.GetAsync(new Uri($"/api/v1/orgs/{a.OrgId}/clinic/doctors", UriKind.Relative), ct)).StatusCode);

        // B cannot attach A's chamber to its own schedule.
        var foreignLocation = await b.Owner.PostJsonAsync($"/api/v1/orgs/{b.OrgId}/clinic/doctors/{b.DoctorId}/schedules", new
        {
            locationId = a.LocationId, weekday = 1, startTime = "10:00", endTime = "11:00", serialCapacity = 5, validFrom = D(date),
        }, ct);
        Assert.Equal("location_not_found", await foreignLocation.ProblemCodeAsync(ct));
    }
}
