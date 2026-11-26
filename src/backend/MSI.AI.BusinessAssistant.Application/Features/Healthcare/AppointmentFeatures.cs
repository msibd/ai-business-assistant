using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Application.Common;
using MSI.AI.BusinessAssistant.Domain.Common;
using MSI.AI.BusinessAssistant.Domain.Healthcare;

namespace MSI.AI.BusinessAssistant.Application.Features.Healthcare;

public sealed record BookAppointmentRequest(
    Guid SessionId, string PatientName, string PatientPhone, short? PatientAge, string VisitType, Guid? ServiceId,
    bool WalkIn);

public sealed record CancelAppointmentRequest(string? Reason);

public sealed record RescheduleRequest(Guid SessionId);

public sealed record AppointmentDto(
    Guid Id, Guid SessionId, DateOnly Date, string StartTime, string EndTime, Guid DoctorId, string DoctorName,
    Guid LocationId, string LocationName, int SerialNo, string BookingCode, string PatientName, string PatientPhone,
    short? PatientAge, string VisitType, Guid? ServiceId, string? ServiceName, decimal? Fee, string Status, string Source,
    DateTimeOffset CreatedAt);

public sealed class BookAppointmentRequestValidator : AbstractValidator<BookAppointmentRequest>
{
    public BookAppointmentRequestValidator()
    {
        RuleFor(x => x.SessionId).NotEmpty();
        RuleFor(x => x.PatientName).NotEmpty().MaximumLength(Appointment.NameMaxLength);
        RuleFor(x => x.PatientPhone).Must(p => BangladeshPhone.Normalize(p) is not null)
            .WithMessage("Use a Bangladeshi mobile number, e.g. 01712345678.");
        RuleFor(x => x.PatientAge).InclusiveBetween((short)0, (short)130);
        RuleFor(x => x.VisitType).Must(v => HealthcareText.Parse<VisitType>(v) is not null)
            .WithMessage("Visit type must be 'new', 'follow_up' or 'report'.");
    }
}

public sealed class CancelAppointmentRequestValidator : AbstractValidator<CancelAppointmentRequest>
{
    public CancelAppointmentRequestValidator() => RuleFor(x => x.Reason).MaximumLength(Appointment.ReasonMaxLength);
}

public sealed class RescheduleRequestValidator : AbstractValidator<RescheduleRequest>
{
    public RescheduleRequestValidator() => RuleFor(x => x.SessionId).NotEmpty();
}

internal static class AppointmentErrors
{
    public static readonly Error SessionFull = Error.Conflict("session_full", "This session has no free serials.", "sessionId");
    public static readonly Error SessionClosed = Error.Conflict("session_closed", "This session is not taking bookings.", "sessionId");
    public static readonly Error SessionPast = Error.Validation("session_in_past", "This session has already passed.", "sessionId");
    public static readonly Error WalkInNotToday = Error.Validation("walk_in_today_only", "Walk-in patients can only be added to today's sessions.", "sessionId");

    public static Error InvalidStatus(string message) => Error.Conflict("invalid_status", message);
}

/// <summary>Appointment use cases. Every seat change happens in one transaction with the appointment row.</summary>
public sealed class AppointmentHandlers(
    IAppDbContext db,
    ICurrentUser currentUser,
    ISerialAllocator serials,
    SessionPlanner planner,
    ClinicClock clinicClock,
    AuditTrail audit,
    TimeProvider clock)
{
    private const int BookingCodeAttempts = 5;

    /// <summary>The day's queue: appointments on a date, ordered by session and serial.</summary>
    public async Task<Result<IReadOnlyList<AppointmentDto>>> ListForDateAsync(DateOnly date, Guid? doctorId, string? status,
        CancellationToken ct)
    {
        await planner.EnsureAsync(date, date, doctorId, ct);
        var statusFilter = HealthcareText.Parse<AppointmentStatus>(status);
        var query = Query().Where(x => x.Session.SessionDate == date && (doctorId == null || x.Session.DoctorId == doctorId));
        if (statusFilter is { } s)
        {
            query = query.Where(x => x.Appointment.Status == s);
        }

        var rows = await query.OrderBy(x => x.Session.StartTime).ThenBy(x => x.DoctorName).ThenBy(x => x.Appointment.SerialNo)
            .ToListAsync(ct);
        return rows.Select(ToDto).ToList();
    }

    public async Task<Result<AppointmentDto>> GetAsync(Guid id, CancellationToken ct)
    {
        var row = await Query().SingleOrDefaultAsync(x => x.Appointment.Id == id, ct);
        return row is null ? Error.NotFound() : ToDto(row);
    }

    /// <summary>
    /// Books the next serial in a session. The serial is reserved by one atomic UPDATE (no overbooking even when
    /// many people book the last seat at once) inside the same transaction as the appointment insert.
    /// </summary>
    public async Task<Result<AppointmentDto>> BookAsync(BookAppointmentRequest r, CancellationToken ct) =>
        await BookCoreAsync(r, r.WalkIn ? AppointmentSource.WalkIn : AppointmentSource.Agent, await CurrentMemberIdAsync(ct),
            null, null, ct);

    /// <summary>
    /// Booking made by the AI for a Messenger customer: same rules and the same atomic serial reservation as staff
    /// bookings, linked to the customer's identity so they can later see or cancel only their own bookings.
    /// </summary>
    public Task<Result<AppointmentDto>> BookForCustomerAsync(BookAppointmentRequest r, Guid customerIdentityId,
        Guid conversationId, CancellationToken ct) =>
        BookCoreAsync(r with { WalkIn = false }, AppointmentSource.Ai, null, customerIdentityId, conversationId, ct);

    private async Task<Result<AppointmentDto>> BookCoreAsync(BookAppointmentRequest r, AppointmentSource source,
        Guid? memberId, Guid? customerIdentityId, Guid? conversationId, CancellationToken ct)
    {
        var session = await db.AppointmentSessions.SingleOrDefaultAsync(s => s.Id == r.SessionId, ct);
        if (session is null)
        {
            return Error.NotFound("session_not_found", "Session not found.");
        }

        var today = await clinicClock.TodayAsync(ct);
        if (session.SessionDate < today)
        {
            return AppointmentErrors.SessionPast;
        }

        if (r.WalkIn && session.SessionDate != today)
        {
            return AppointmentErrors.WalkInNotToday;
        }

        if (session.Status != SessionStatus.Open)
        {
            return AppointmentErrors.SessionClosed;
        }

        if (r.ServiceId is { } serviceId && !await db.ClinicServices.AnyAsync(s => s.Id == serviceId && s.IsActive, ct))
        {
            return Error.Validation("service_not_found", "Choose an active service.", "serviceId");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var serial = await serials.TryReserveAsync(session.Id, ct);
        if (serial is null)
        {
            return AppointmentErrors.SessionFull;
        }

        var code = await NewBookingCodeAsync(ct);
        var appointment = Appointment.Book(session, serial.Value, code, r.PatientName,
            BangladeshPhone.Normalize(r.PatientPhone)!, r.PatientAge, HealthcareText.Parse<VisitType>(r.VisitType)!.Value,
            r.ServiceId, source, memberId, clock.GetUtcNow(), customerIdentityId, conversationId);
        db.Appointments.Add(appointment);
        audit.Record("appointment.booked", appointment.OrganizationId, "appointment", appointment.Id,
            new { session.Id, serial, appointment.BookingCode, source = HealthcareText.Snake(appointment.Source) });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return (await GetAsync(appointment.Id, ct)).Value;
    }

    public Task<Result<AppointmentDto>> MarkArrivedAsync(Guid id, CancellationToken ct) =>
        ChangeStatusAsync(id, "appointment.arrived", a => a.MarkArrived(clock.GetUtcNow()), ct);

    public Task<Result<AppointmentDto>> MarkSeenAsync(Guid id, CancellationToken ct) =>
        ChangeStatusAsync(id, "appointment.seen", a => a.MarkSeen(clock.GetUtcNow()), ct);

    public Task<Result<AppointmentDto>> MarkNoShowAsync(Guid id, CancellationToken ct) =>
        ChangeStatusAsync(id, "appointment.no_show", a => a.MarkNoShow(clock.GetUtcNow()), ct);

    /// <summary>Cancels and frees the seat for someone else (the serial number itself is not reused).</summary>
    public async Task<Result<AppointmentDto>> CancelAsync(Guid id, CancelAppointmentRequest r, CancellationToken ct)
    {
        var appointment = await db.Appointments.SingleOrDefaultAsync(a => a.Id == id, ct);
        if (appointment is null)
        {
            return Error.NotFound();
        }

        try
        {
            appointment.Cancel(r.Reason, clock.GetUtcNow());
        }
        catch (DomainException e)
        {
            return AppointmentErrors.InvalidStatus(e.Message);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await serials.ReleaseAsync(appointment.SessionId, ct);
        audit.Record("appointment.cancelled", appointment.OrganizationId, "appointment", appointment.Id, new { r.Reason });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (await GetAsync(id, ct)).Value;
    }

    /// <summary>Moves a booking to another session: reserve the new seat, release the old one, one transaction.</summary>
    public async Task<Result<AppointmentDto>> RescheduleAsync(Guid id, RescheduleRequest r, CancellationToken ct)
    {
        var appointment = await db.Appointments.SingleOrDefaultAsync(a => a.Id == id, ct);
        if (appointment is null)
        {
            return Error.NotFound();
        }

        if (appointment.Status != AppointmentStatus.Booked)
        {
            return AppointmentErrors.InvalidStatus("Only a booked appointment can be rescheduled.");
        }

        if (r.SessionId == appointment.SessionId)
        {
            return Error.Validation("same_session", "Choose a different session.", "sessionId");
        }

        var target = await db.AppointmentSessions.SingleOrDefaultAsync(s => s.Id == r.SessionId, ct);
        if (target is null)
        {
            return Error.NotFound("session_not_found", "Session not found.");
        }

        if (target.SessionDate < await clinicClock.TodayAsync(ct))
        {
            return AppointmentErrors.SessionPast;
        }

        if (target.Status != SessionStatus.Open)
        {
            return AppointmentErrors.SessionClosed;
        }

        var oldSessionId = appointment.SessionId;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var serial = await serials.TryReserveAsync(target.Id, ct);
        if (serial is null)
        {
            return AppointmentErrors.SessionFull;
        }

        await serials.ReleaseAsync(oldSessionId, ct);
        appointment.MoveTo(target, serial.Value, clock.GetUtcNow());
        audit.Record("appointment.rescheduled", appointment.OrganizationId, "appointment", appointment.Id,
            new { fromSession = oldSessionId, toSession = target.Id, serial });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (await GetAsync(id, ct)).Value;
    }

    private async Task<Result<AppointmentDto>> ChangeStatusAsync(Guid id, string action, Action<Appointment> change,
        CancellationToken ct)
    {
        var appointment = await db.Appointments.SingleOrDefaultAsync(a => a.Id == id, ct);
        if (appointment is null)
        {
            return Error.NotFound();
        }

        try
        {
            change(appointment);
        }
        catch (DomainException e)
        {
            return AppointmentErrors.InvalidStatus(e.Message);
        }

        audit.Record(action, appointment.OrganizationId, "appointment", appointment.Id);
        await db.SaveChangesAsync(ct);
        return (await GetAsync(id, ct)).Value;
    }

    private async Task<string> NewBookingCodeAsync(CancellationToken ct)
    {
        for (var attempt = 0; attempt < BookingCodeAttempts; attempt++)
        {
            var code = BookingCodes.New();
            if (!await db.Appointments.AnyAsync(a => a.BookingCode == code, ct))
            {
                return code; // the unique index still guards the (tiny) race window
            }
        }

        throw new InvalidOperationException("Could not generate a unique booking code.");
    }

    private async Task<Guid?> CurrentMemberIdAsync(CancellationToken ct) =>
        await db.OrganizationMembers.Where(m => m.UserId == currentUser.UserId).Select(m => (Guid?)m.Id).SingleOrDefaultAsync(ct);

    // Init properties (not a positional record) so EF Core can filter and sort after this projection.
    private sealed class Row
    {
        public required Appointment Appointment { get; init; }
        public required AppointmentSession Session { get; init; }
        public required string DoctorName { get; init; }
        public required string LocationName { get; init; }
        public string? ServiceName { get; init; }
    }

    private IQueryable<Row> Query() =>
        from a in db.Appointments
        join s in db.AppointmentSessions on a.SessionId equals s.Id
        join d in db.Doctors on s.DoctorId equals d.Id
        join l in db.ClinicLocations on s.LocationId equals l.Id
        join sv in db.ClinicServices on a.ServiceId equals (Guid?)sv.Id into services
        from sv in services.DefaultIfEmpty()
        select new Row { Appointment = a, Session = s, DoctorName = d.Name, LocationName = l.Name, ServiceName = sv == null ? null : sv.Name };

    private static AppointmentDto ToDto(Row x) => new(
        x.Appointment.Id, x.Session.Id, x.Session.SessionDate, TimeText.Format(x.Session.StartTime),
        TimeText.Format(x.Session.EndTime), x.Session.DoctorId, x.DoctorName, x.Session.LocationId, x.LocationName,
        x.Appointment.SerialNo, x.Appointment.BookingCode, x.Appointment.PatientName, x.Appointment.PatientPhone,
        x.Appointment.PatientAge, HealthcareText.Snake(x.Appointment.VisitType), x.Appointment.ServiceId, x.ServiceName,
        x.Appointment.Fee, HealthcareText.Snake(x.Appointment.Status), HealthcareText.Snake(x.Appointment.Source),
        x.Appointment.CreatedAt);
}
