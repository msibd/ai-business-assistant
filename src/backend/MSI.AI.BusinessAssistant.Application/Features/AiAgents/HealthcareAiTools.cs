using System.ComponentModel;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Application.Features.Healthcare;
using MSI.AI.BusinessAssistant.Domain.AiAgents;
using MSI.AI.BusinessAssistant.Domain.Healthcare;

namespace MSI.AI.BusinessAssistant.Application.Features.AiAgents;

/// <summary>
/// State of one AI run, shared with the tools. Ids come from the server (the conversation being answered),
/// never from the model, so a tool can only see or change this customer's data inside this business.
/// </summary>
public sealed class AiRunContext
{
    public AiRunContext(Guid conversationId, Guid customerId, Guid customerIdentityId, BookingMode bookingMode)
    {
        ConversationId = conversationId;
        CustomerId = customerId;
        CustomerIdentityId = customerIdentityId;
        BookingMode = bookingMode;
    }

    private AiRunContext(BookingMode bookingMode)
    {
        BookingMode = bookingMode;
        IsTest = true;
    }

    /// <summary>
    /// The owner's "try the AI" console: no customer, no conversation, and tools that would change data only
    /// pretend (a test must never book a real serial or edit a real customer).
    /// </summary>
    public static AiRunContext ForTest(BookingMode bookingMode) => new(bookingMode);

    public Guid? ConversationId { get; }
    public Guid? CustomerId { get; }
    public Guid? CustomerIdentityId { get; }
    public BookingMode BookingMode { get; }
    public bool IsTest { get; }

    /// <summary>Everything the tools returned in this run; the output check only allows numbers found here.</summary>
    public StringBuilder Facts { get; } = new();

    public int ToolCalls { get; set; }
    public bool HandoffRequested { get; private set; }
    public string? HandoffReason { get; private set; }

    public void RequestHandoff(string reason)
    {
        HandoffRequested = true;
        HandoffReason ??= reason;
    }
}

/// <summary>
/// The healthcare pack's AI tools (API-DESIGN "Internal AI tool contracts"). Each tool calls the same handlers staff
/// use, so booking rules exist once. Results are small JSON objects; errors are returned as {"error": code} so the
/// model can explain or hand off, never as exceptions.
/// </summary>
public sealed class HealthcareAiTools(
    IAppDbContext db,
    DoctorHandlers doctors,
    ServiceHandlers services,
    SessionHandlers sessions,
    AppointmentHandlers appointments,
    ClinicClock clinicClock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public IList<AITool> Create(AiRunContext ctx)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        return
        [
            AIFunctionFactory.Create(
                ([Description("Optional: specialty or service the patient mentioned, e.g. 'root canal', 'দাঁত তোলা'.")] string? serviceOrSpecialty = null,
                 CancellationToken ct = default) => Run(ctx, () => ListDoctorsAsync(serviceOrSpecialty, ct)),
                "list_doctors",
                "Lists the clinic's active doctors (with specialty) and services (with fee range). Use before talking about doctors, services or fees."),
            AIFunctionFactory.Create(
                ([Description("Doctor id from list_doctors.")] Guid doctorId,
                 [Description("First date to search, yyyy-MM-dd. Omit for today.")] string? fromDate = null,
                 [Description("How many days to search, 1-14. Default 7.")] int? days = null,
                 CancellationToken ct = default) => Run(ctx, () => AvailableSessionsAsync(doctorId, fromDate, days, ct)),
                "get_available_sessions",
                "Lists the doctor's upcoming sessions that still have free serials, with date, time, chamber, free serials and fees. The only source for availability and fees."),
            AIFunctionFactory.Create(
                ([Description("Session id from get_available_sessions.")] Guid sessionId,
                 [Description("Patient's name (may differ from the person messaging).")] string patientName,
                 [Description("Patient's Bangladeshi mobile number, e.g. 01712345678.")] string patientPhone,
                 [Description("'new', 'follow_up' or 'report'.")] string visitType,
                 [Description("Optional service id from list_doctors.")] Guid? serviceId = null,
                 [Description("Optional patient age in years.")] int? patientAge = null,
                 CancellationToken ct = default) => Run(ctx, () => BookAsync(ctx, sessionId, patientName, patientPhone, visitType, serviceId, patientAge, ct)),
                "book_serial",
                "Books a serial. Only call after the patient confirmed the session and gave name, phone and visit type. Returns serial number, booking code, date, time, chamber and fee."),
            AIFunctionFactory.Create(
                (CancellationToken ct = default) => Run(ctx, () => MyAppointmentsAsync(ctx, ct)),
                "find_my_appointments",
                "Lists upcoming serials booked from this Messenger conversation's customer."),
            AIFunctionFactory.Create(
                ([Description("Booking code of the patient's appointment.")] string bookingCode, CancellationToken ct = default) =>
                    Run(ctx, () => CancelAsync(ctx, bookingCode, ct)),
                "cancel_appointment",
                "Cancels one of this customer's own upcoming appointments by booking code, after the patient confirmed."),
            AIFunctionFactory.Create(
                ([Description("Booking code of the patient's appointment.")] string bookingCode,
                 [Description("New session id from get_available_sessions.")] Guid newSessionId,
                 CancellationToken ct = default) => Run(ctx, () => RescheduleAsync(ctx, bookingCode, newSessionId, ct)),
                "reschedule_appointment",
                "Moves one of this customer's own appointments to another session, after the patient confirmed."),
            AIFunctionFactory.Create(
                ([Description("Customer's name if they said it.")] string? name = null,
                 [Description("Customer's mobile number if they gave it.")] string? phone = null,
                 [Description("Short note for staff about what the customer wants (no medical details).")] string? note = null,
                 CancellationToken ct = default) => Run(ctx, () => SaveLeadAsync(ctx, name, phone, note, ct)),
                "save_lead_details",
                "Saves the customer's name, phone and interest for the clinic staff (lead capture)."),
            AIFunctionFactory.Create(
                ([Description("One of: medical_question, customer_asked, complaint, low_confidence, booking_request.")] string reason,
                 [Description("One-sentence summary for staff.")] string summary) =>
                {
                    ctx.ToolCalls++;
                    ctx.RequestHandoff(HandoffReasons.ModelChoosable.Contains(reason) ? reason : HandoffReasons.LowConfidence);
                    _ = summary; // shown to staff via the conversation in a later slice; not stored with medical details
                    return "{\"ok\":true}";
                },
                "handoff_to_human",
                "Hands the conversation to clinic staff. Use for medical questions, complaints, refunds/discounts, when the customer asks for a person, or when you are not sure."),
        ];
    }

    private static async Task<string> Run(AiRunContext ctx, Func<Task<object>> action)
    {
        ctx.ToolCalls++;
        var json = JsonSerializer.Serialize(await action(), Json);
        ctx.Facts.AppendLine(json);
        return json;
    }

    private async Task<object> ListDoctorsAsync(string? query, CancellationToken ct)
    {
        var docs = (await doctors.ListAsync(ct)).Value.Where(d => d.IsActive).ToList();
        var svc = (await services.ListAsync(ct)).Value.Where(s => s.IsActive).ToList();
        if (!string.IsNullOrWhiteSpace(query))
        {
            var q = query.Trim();
            var matchingDocs = docs.Where(d => Contains(d.Specialty, q) || Contains(d.Name, q)).ToList();
            docs = matchingDocs.Count > 0 ? matchingDocs : docs;
        }

        return new
        {
            doctors = docs.Select(d => new { d.Id, d.Name, d.Title, d.Qualifications, d.Specialty }),
            services = svc.Select(s => new { s.Id, s.Name, s.Aliases, s.FeeFrom, s.FeeTo, s.TypicalVisits }),
        };
    }

    private async Task<object> AvailableSessionsAsync(Guid doctorId, string? fromDate, int? days, CancellationToken ct)
    {
        var now = await clinicClock.LocalNowAsync(ct);
        var today = DateOnly.FromDateTime(now);
        var from = DateOnly.TryParse(fromDate, System.Globalization.CultureInfo.InvariantCulture, out var f) && f > today ? f : today;
        var span = Math.Clamp(days ?? 7, 1, 14);
        var result = await sessions.ListAsync(from, from.AddDays(span - 1), doctorId, ct);
        if (!result.IsSuccess)
        {
            return new { error = result.FirstError.Code };
        }

        var nowTime = TimeOnly.FromDateTime(now).ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        var open = result.Value
            .Where(s => s.Status == "open" && s.Free > 0 && (s.Date > today || string.CompareOrdinal(s.EndTime, nowTime) > 0))
            .Take(20)
            .Select(s => new
            {
                sessionId = s.Id, date = s.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                weekday = s.Date.DayOfWeek.ToString(), s.StartTime, s.EndTime, chamber = s.LocationName, s.DoctorName,
                freeSerials = s.Free, s.FeeNew, s.FeeFollowUp, s.FeeReport,
            })
            .ToList();
        return open.Count == 0 ? new { sessions = open, note = "no_free_sessions_in_range" } : new { sessions = open };
    }

    private async Task<object> BookAsync(AiRunContext ctx, Guid sessionId, string name, string phone, string visitType,
        Guid? serviceId, int? age, CancellationToken ct)
    {
        if (ctx.BookingMode == BookingMode.Request)
        {
            // D20: this clinic confirms bookings itself; staff take over with the details the AI collected.
            ctx.RequestHandoff(HandoffReasons.BookingRequest);
            return new { status = "request_forwarded_to_staff" };
        }

        if (BangladeshPhone.Normalize(phone) is null)
        {
            return new { error = "invalid_phone", hint = "Ask for an 11-digit Bangladeshi mobile number like 01712345678." };
        }

        if (HealthcareText.Parse<VisitType>(visitType) is null || string.IsNullOrWhiteSpace(name) || name.Length > Appointment.NameMaxLength)
        {
            return new { error = "invalid_input" };
        }

        if (ctx.IsTest)
        {
            return await TestBookingAsync(sessionId, name, visitType, ct);
        }

        var booked = await appointments.BookForCustomerAsync(
            new BookAppointmentRequest(sessionId, name.Trim(), phone, age is >= 0 and <= 130 ? (short)age : null, visitType, serviceId, false),
            ctx.CustomerIdentityId!.Value, ctx.ConversationId!.Value, ct);
        if (!booked.IsSuccess)
        {
            return new { error = booked.FirstError.Code };
        }

        var a = booked.Value;
        return new
        {
            status = "booked", a.SerialNo, a.BookingCode, date = a.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            a.StartTime, a.EndTime, a.DoctorName, chamber = a.LocationName, a.Fee, a.PatientName,
        };
    }

    private async Task<object> MyAppointmentsAsync(AiRunContext ctx, CancellationToken ct)
    {
        // Without a customer identity (test console) nothing is "own": never match bookings that have no identity.
        if (ctx.CustomerIdentityId is not { } identityId)
        {
            return new { appointments = Array.Empty<object>() };
        }

        var today = await clinicClock.TodayAsync(ct);
        var ids = await db.Appointments
            .Where(a => a.CustomerIdentityId == identityId && a.Status == AppointmentStatus.Booked)
            .Join(db.AppointmentSessions.Where(s => s.SessionDate >= today), a => a.SessionId, s => s.Id, (a, s) => a.Id)
            .Take(10)
            .ToListAsync(ct);
        var list = new List<object>();
        foreach (var id in ids)
        {
            var a = (await appointments.GetAsync(id, ct)).Value;
            list.Add(new
            {
                a.BookingCode, a.SerialNo, date = a.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
                a.StartTime, a.DoctorName, chamber = a.LocationName, a.PatientName,
            });
        }

        return new { appointments = list };
    }

    private async Task<object> CancelAsync(AiRunContext ctx, string bookingCode, CancellationToken ct)
    {
        var id = await OwnAppointmentIdAsync(ctx, bookingCode, ct);
        if (id is null)
        {
            return new { error = "not_found" };
        }

        var r = await appointments.CancelAsync(id.Value, new CancelAppointmentRequest("Cancelled by the patient via Messenger"), ct);
        return r.IsSuccess ? new { status = "cancelled", r.Value.BookingCode } : new { error = r.FirstError.Code };
    }

    private async Task<object> RescheduleAsync(AiRunContext ctx, string bookingCode, Guid newSessionId, CancellationToken ct)
    {
        var id = await OwnAppointmentIdAsync(ctx, bookingCode, ct);
        if (id is null)
        {
            return new { error = "not_found" };
        }

        var r = await appointments.RescheduleAsync(id.Value, new RescheduleRequest(newSessionId), ct);
        if (!r.IsSuccess)
        {
            return new { error = r.FirstError.Code };
        }

        var a = r.Value;
        return new
        {
            status = "rescheduled", a.SerialNo, a.BookingCode, date = a.Date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            a.StartTime, a.DoctorName, chamber = a.LocationName, a.Fee,
        };
    }

    private async Task<object> SaveLeadAsync(AiRunContext ctx, string? name, string? phone, string? note, CancellationToken ct)
    {
        if (ctx.IsTest)
        {
            return new { status = "saved_test_only" };
        }

        var customer = await db.Customers.SingleAsync(c => c.Id == ctx.CustomerId, ct);
        var normalized = BangladeshPhone.Normalize(phone);
        var notes = string.IsNullOrWhiteSpace(note) ? customer.Notes : $"{customer.Notes}\n[AI] {note.Trim()}".Trim();
        if (notes is { Length: > Domain.Messaging.Customer.NotesMaxLength })
        {
            notes = notes[^Domain.Messaging.Customer.NotesMaxLength..];
        }

        customer.UpdateDetails(string.IsNullOrWhiteSpace(name) ? customer.DisplayName : name.Trim()[..Math.Min(name.Trim().Length, 200)],
            normalized ?? customer.Phone, notes, customer.Tags.Contains("lead") ? customer.Tags : [.. customer.Tags, "lead"]);
        await db.SaveChangesAsync(ct);
        return new { status = "saved", phoneSaved = normalized is not null };
    }

    private async Task<Guid?> OwnAppointmentIdAsync(AiRunContext ctx, string bookingCode, CancellationToken ct)
    {
        // Without a customer identity (test console) nothing is "own": never match bookings that have no identity.
        if (ctx.CustomerIdentityId is not { } identityId)
        {
            return null;
        }

        var code = bookingCode.Trim().ToUpperInvariant();
        return await db.Appointments
            .Where(a => a.BookingCode == code && a.CustomerIdentityId == identityId)
            .Select(a => (Guid?)a.Id)
            .SingleOrDefaultAsync(ct);
    }

    /// <summary>Test console: shows what a booking would look like without reserving a seat.</summary>
    private async Task<object> TestBookingAsync(Guid sessionId, string name, string visitType, CancellationToken ct)
    {
        var session = await db.AppointmentSessions.SingleOrDefaultAsync(s => s.Id == sessionId, ct);
        if (session is null)
        {
            return new { error = "session_not_found" };
        }

        if (session.BookedCount >= session.Capacity || session.Status != SessionStatus.Open)
        {
            return new { error = "session_full" };
        }

        var doctor = await db.Doctors.Where(d => d.Id == session.DoctorId).Select(d => d.Name).SingleAsync(ct);
        var chamber = await db.ClinicLocations.Where(l => l.Id == session.LocationId).Select(l => l.Name).SingleAsync(ct);
        return new
        {
            status = "test_only_not_booked", serialNo = session.BookedCount + 1, bookingCode = "TEST01",
            date = session.SessionDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            startTime = session.StartTime.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            doctorName = doctor, chamber, fee = session.Fees.For(HealthcareText.Parse<VisitType>(visitType)!.Value),
            patientName = name.Trim(),
        };
    }

    private static bool Contains(string? value, string query) =>
        value is not null && value.Contains(query, StringComparison.OrdinalIgnoreCase);
}
