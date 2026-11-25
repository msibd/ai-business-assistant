using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Application.Common;
using MSI.AI.BusinessAssistant.Domain.Common;
using MSI.AI.BusinessAssistant.Domain.Healthcare;

namespace MSI.AI.BusinessAssistant.Application.Features.Healthcare;

public sealed record ScheduleRequest(
    Guid LocationId, int Weekday, string StartTime, string EndTime, int SerialCapacity,
    decimal? FeeNew, decimal? FeeFollowUp, decimal? FeeReport, DateOnly ValidFrom, DateOnly? ValidTo);

public sealed record ScheduleDto(
    Guid Id, Guid DoctorId, Guid LocationId, int Weekday, string StartTime, string EndTime, int SerialCapacity,
    decimal? FeeNew, decimal? FeeFollowUp, decimal? FeeReport, DateOnly ValidFrom, DateOnly? ValidTo);

public sealed record ScheduleChangeResult(ScheduleDto? Schedule, int BookedSessionsKept);

public sealed record OverrideRequest(Guid DoctorId, Guid? LocationId, DateOnly Date, string Kind,
    string? StartTime, string? EndTime, int? SerialCapacity, string? Note);

public sealed record OverrideDto(Guid Id, Guid DoctorId, Guid? LocationId, DateOnly Date, string Kind,
    string? StartTime, string? EndTime, int? SerialCapacity, string? Note);

public sealed record OverrideChangeResult(OverrideDto? Override, int AffectedBookings);

public sealed record SessionDto(
    Guid Id, Guid DoctorId, string DoctorName, Guid LocationId, string LocationName, DateOnly Date,
    string StartTime, string EndTime, int Capacity, int Booked, int Free, string Status,
    decimal? FeeNew, decimal? FeeFollowUp, decimal? FeeReport);

internal static class TimeText
{
    public static bool TryParse(string? value, out TimeOnly time) =>
        TimeOnly.TryParseExact(value, "HH:mm", System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out time);

    public static TimeOnly Parse(string value) => TryParse(value, out var t) ? t : throw new FormatException(value);

    public static string Format(TimeOnly t) => t.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
}

public sealed class ScheduleRequestValidator : AbstractValidator<ScheduleRequest>
{
    public ScheduleRequestValidator()
    {
        RuleFor(x => x.LocationId).NotEmpty();
        RuleFor(x => x.Weekday).InclusiveBetween(0, 6);
        RuleFor(x => x.StartTime).Must(t => TimeText.TryParse(t, out _)).WithMessage("Use HH:mm, e.g. 17:00.");
        RuleFor(x => x.EndTime).Must(t => TimeText.TryParse(t, out _)).WithMessage("Use HH:mm, e.g. 21:00.");
        RuleFor(x => x).Must(x => !TimeText.TryParse(x.StartTime, out var s) || !TimeText.TryParse(x.EndTime, out var e) || e > s)
            .WithName("EndTime").WithMessage("The session must end after it starts.");
        RuleFor(x => x.SerialCapacity).InclusiveBetween(1, DoctorSchedule.MaxCapacity);
        RuleFor(x => x.FeeNew).GreaterThanOrEqualTo(0).LessThanOrEqualTo(10_000_000);
        RuleFor(x => x.FeeFollowUp).GreaterThanOrEqualTo(0).LessThanOrEqualTo(10_000_000);
        RuleFor(x => x.FeeReport).GreaterThanOrEqualTo(0).LessThanOrEqualTo(10_000_000);
        RuleFor(x => x).Must(x => x.ValidTo is null || x.ValidTo >= x.ValidFrom)
            .WithName("ValidTo").WithMessage("The schedule must end after it starts.");
    }
}

public sealed class OverrideRequestValidator : AbstractValidator<OverrideRequest>
{
    public OverrideRequestValidator()
    {
        RuleFor(x => x.DoctorId).NotEmpty();
        RuleFor(x => x.Kind).Must(k => k is "closed" or "changed").WithMessage("Kind must be 'closed' or 'changed'.");
        RuleFor(x => x.Note).MaximumLength(300);
        When(x => x.Kind == "changed", () =>
        {
            RuleFor(x => x.StartTime).Must(t => TimeText.TryParse(t, out _)).WithMessage("Use HH:mm.");
            RuleFor(x => x.EndTime).Must(t => TimeText.TryParse(t, out _)).WithMessage("Use HH:mm.");
            RuleFor(x => x).Must(x => !TimeText.TryParse(x.StartTime, out var s) || !TimeText.TryParse(x.EndTime, out var e) || e > s)
                .WithName("EndTime").WithMessage("The session must end after it starts.");
            RuleFor(x => x.SerialCapacity).NotNull().InclusiveBetween(1, DoctorSchedule.MaxCapacity);
        });
    }
}

internal static class ScheduleMapping
{
    public static ScheduleDto ToDto(this DoctorSchedule s) => new(
        s.Id, s.DoctorId, s.LocationId, (int)s.Weekday, TimeText.Format(s.StartTime), TimeText.Format(s.EndTime),
        s.SerialCapacity, s.FeeNew, s.FeeFollowUp, s.FeeReport, s.ValidFrom, s.ValidTo);

    public static OverrideDto ToDto(this ScheduleOverride e) => new(
        e.Id, e.DoctorId, e.LocationId, e.OverrideDate, HealthcareText.Snake(e.Kind),
        e.StartTime is { } s ? TimeText.Format(s) : null, e.EndTime is { } en ? TimeText.Format(en) : null,
        e.SerialCapacity, e.Note);
}

/// <summary>
/// Creates the concrete sessions for a date range from the weekly schedules and exceptions, on demand
/// (when someone looks at or books those dates). Existing sessions are never changed here, so serials
/// already given keep their place. Concurrent callers may race; the unique index decides and the loser
/// simply re-reads.
/// </summary>
public sealed class SessionPlanner(IAppDbContext db, TimeProvider clock)
{
    public const int MaxRangeDays = 31;

    public async Task EnsureAsync(DateOnly from, DateOnly to, Guid? doctorId, CancellationToken ct)
    {
        if (to < from || to.DayNumber - from.DayNumber >= MaxRangeDays)
        {
            throw new ArgumentOutOfRangeException(nameof(to), "Range must be 1–31 days.");
        }

        var schedules = await db.DoctorSchedules
            .Where(s => doctorId == null || s.DoctorId == doctorId)
            .Where(s => s.ValidFrom <= to && (s.ValidTo == null || s.ValidTo >= from))
            .Join(db.Doctors.Where(d => d.IsActive), s => s.DoctorId, d => d.Id, (s, _) => s)
            .Join(db.ClinicLocations.Where(l => l.IsActive), s => s.LocationId, l => l.Id, (s, _) => s)
            .ToListAsync(ct);
        if (schedules.Count == 0)
        {
            return;
        }

        var scheduleIds = schedules.Select(s => s.Id).ToList();
        var existing = (await db.AppointmentSessions
                .Where(s => s.ScheduleId != null && scheduleIds.Contains(s.ScheduleId.Value))
                .Where(s => s.SessionDate >= from && s.SessionDate <= to)
                .Select(s => new { ScheduleId = s.ScheduleId!.Value, s.SessionDate })
                .ToListAsync(ct))
            .Select(x => (x.ScheduleId, x.SessionDate)).ToHashSet();
        var exceptions = await db.ScheduleOverrides
            .Where(e => e.OverrideDate >= from && e.OverrideDate <= to)
            .ToListAsync(ct);

        var now = clock.GetUtcNow();
        var added = new List<AppointmentSession>();
        for (var date = from; date <= to; date = date.AddDays(1))
        {
            foreach (var schedule in schedules.Where(s => s.AppliesOn(date) && !existing.Contains((s.Id, date))))
            {
                var exception = exceptions
                    .Where(e => e.AppliesTo(schedule.DoctorId, schedule.LocationId, date))
                    .OrderByDescending(e => e.LocationId.HasValue) // a location-specific exception wins
                    .FirstOrDefault();
                added.Add(AppointmentSession.FromSchedule(schedule, date, exception, now));
            }
        }

        if (added.Count == 0)
        {
            return;
        }

        db.AppointmentSessions.AddRange(added);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Another request created (some of) these sessions at the same moment. Drop ours; theirs stand.
            foreach (var entry in db.ChangeTracker.Entries<AppointmentSession>().Where(e => e.State == EntityState.Added).ToList())
            {
                entry.State = EntityState.Detached;
            }
        }
    }
}

public sealed class ScheduleHandlers(IAppDbContext db, ITenantContext tenant, AuditTrail audit, ClinicClock clinicClock,
    TimeProvider clock)
{
    public async Task<Result<IReadOnlyList<ScheduleDto>>> ListAsync(Guid doctorId, CancellationToken ct)
    {
        if (!await db.Doctors.AnyAsync(d => d.Id == doctorId, ct))
        {
            return Error.NotFound();
        }

        var schedules = await db.DoctorSchedules.Where(s => s.DoctorId == doctorId)
            .OrderBy(s => s.Weekday).ThenBy(s => s.StartTime).ToListAsync(ct);
        return schedules.Select(s => s.ToDto()).ToList();
    }

    public async Task<Result<ScheduleChangeResult>> CreateAsync(Guid doctorId, ScheduleRequest r, CancellationToken ct)
    {
        var check = await CheckAsync(doctorId, null, r, ct);
        if (!check.IsSuccess)
        {
            return Result<ScheduleChangeResult>.Failure(check.Errors);
        }

        var schedule = DoctorSchedule.Create(tenant.OrganizationId!.Value, doctorId, r.LocationId, (DayOfWeek)r.Weekday,
            TimeText.Parse(r.StartTime), TimeText.Parse(r.EndTime), r.SerialCapacity, new Fees(r.FeeNew, r.FeeFollowUp, r.FeeReport),
            r.ValidFrom, r.ValidTo, clock.GetUtcNow());
        db.DoctorSchedules.Add(schedule);
        audit.Record("clinic.schedule_created", schedule.OrganizationId, "doctor_schedule", schedule.Id);
        await db.SaveChangesAsync(ct);
        return new ScheduleChangeResult(schedule.ToDto(), 0);
    }

    /// <summary>
    /// Updates the template. Future sessions without bookings are removed (they are re-created from the new
    /// template); sessions that already have serials keep their old times so patients' bookings stay valid.
    /// </summary>
    public async Task<Result<ScheduleChangeResult>> UpdateAsync(Guid doctorId, Guid scheduleId, ScheduleRequest r, CancellationToken ct)
    {
        var schedule = await db.DoctorSchedules.SingleOrDefaultAsync(s => s.Id == scheduleId && s.DoctorId == doctorId, ct);
        if (schedule is null)
        {
            return Error.NotFound();
        }

        var check = await CheckAsync(doctorId, scheduleId, r, ct);
        if (!check.IsSuccess)
        {
            return Result<ScheduleChangeResult>.Failure(check.Errors);
        }

        schedule.Update(r.LocationId, (DayOfWeek)r.Weekday, TimeText.Parse(r.StartTime), TimeText.Parse(r.EndTime),
            r.SerialCapacity, new Fees(r.FeeNew, r.FeeFollowUp, r.FeeReport), r.ValidFrom, r.ValidTo);
        var kept = await RemoveEmptyFutureSessionsAsync(scheduleId, ct);
        audit.Record("clinic.schedule_updated", schedule.OrganizationId, "doctor_schedule", schedule.Id, new { bookedSessionsKept = kept });
        await db.SaveChangesAsync(ct);
        return new ScheduleChangeResult(schedule.ToDto(), kept);
    }

    public async Task<Result<ScheduleChangeResult>> DeleteAsync(Guid doctorId, Guid scheduleId, CancellationToken ct)
    {
        var schedule = await db.DoctorSchedules.SingleOrDefaultAsync(s => s.Id == scheduleId && s.DoctorId == doctorId, ct);
        if (schedule is null)
        {
            return Error.NotFound();
        }

        var kept = await RemoveEmptyFutureSessionsAsync(scheduleId, ct);
        db.DoctorSchedules.Remove(schedule); // sessions with bookings keep existing (schedule_id set to null)
        audit.Record("clinic.schedule_deleted", schedule.OrganizationId, "doctor_schedule", schedule.Id, new { bookedSessionsKept = kept });
        await db.SaveChangesAsync(ct);
        return new ScheduleChangeResult(null, kept);
    }

    private async Task<int> RemoveEmptyFutureSessionsAsync(Guid scheduleId, CancellationToken ct)
    {
        var today = await clinicClock.TodayAsync(ct);
        var future = await db.AppointmentSessions
            .Where(s => s.ScheduleId == scheduleId && s.SessionDate >= today)
            .ToListAsync(ct);
        db.AppointmentSessions.RemoveRange(future.Where(s => s.BookedCount == 0 && s.LastSerialNo == 0));
        return future.Count(s => s.BookedCount > 0 || s.LastSerialNo > 0);
    }

    /// <summary>Doctor and location must exist and be active, and the doctor cannot be in two sessions at once.</summary>
    private async Task<Result> CheckAsync(Guid doctorId, Guid? scheduleId, ScheduleRequest r, CancellationToken ct)
    {
        if (!await db.Doctors.AnyAsync(d => d.Id == doctorId && d.IsActive, ct))
        {
            return Error.NotFound();
        }

        if (!await db.ClinicLocations.AnyAsync(l => l.Id == r.LocationId && l.IsActive, ct))
        {
            return Error.Validation("location_not_found", "Choose an active chamber.", "locationId");
        }

        var others = await db.DoctorSchedules.Where(s => s.DoctorId == doctorId && s.Id != scheduleId).ToListAsync(ct);
        var overlaps = others.Any(s => s.OverlapsWith((DayOfWeek)r.Weekday, TimeText.Parse(r.StartTime),
            TimeText.Parse(r.EndTime), r.ValidFrom, r.ValidTo));
        return overlaps
            ? Error.Conflict("schedule_overlap", "This doctor already has a session at that time.", "startTime")
            : Result.Success();
    }
}

public sealed class OverrideHandlers(IAppDbContext db, ITenantContext tenant, AuditTrail audit, ClinicClock clinicClock,
    TimeProvider clock)
{
    public async Task<Result<IReadOnlyList<OverrideDto>>> ListAsync(DateOnly? from, CancellationToken ct)
    {
        var start = from ?? await clinicClock.TodayAsync(ct);
        var list = await db.ScheduleOverrides.Where(e => e.OverrideDate >= start)
            .OrderBy(e => e.OverrideDate).Take(200).ToListAsync(ct);
        return list.Select(e => e.ToDto()).ToList();
    }

    /// <summary>
    /// Records leave or changed hours. Already-created sessions on that date are adjusted: a closure stops new
    /// bookings; changed hours apply to sessions without bookings. Existing bookings are counted so staff can
    /// call those patients.
    /// </summary>
    public async Task<Result<OverrideChangeResult>> CreateAsync(OverrideRequest r, CancellationToken ct)
    {
        if (!await db.Doctors.AnyAsync(d => d.Id == r.DoctorId, ct))
        {
            return Error.Validation("doctor_not_found", "Choose a doctor.", "doctorId");
        }

        if (r.LocationId is { } locationId && !await db.ClinicLocations.AnyAsync(l => l.Id == locationId, ct))
        {
            return Error.Validation("location_not_found", "Choose a chamber.", "locationId");
        }

        if (r.Date < await clinicClock.TodayAsync(ct))
        {
            return Error.Validation("date_in_past", "Choose today or a future date.", "date");
        }

        var kind = r.Kind == "changed" ? ScheduleOverrideKind.Changed : ScheduleOverrideKind.Closed;
        ScheduleOverride exception;
        try
        {
            exception = ScheduleOverride.Create(tenant.OrganizationId!.Value, r.DoctorId, r.LocationId, r.Date, kind,
                r.StartTime is null ? null : TimeText.Parse(r.StartTime), r.EndTime is null ? null : TimeText.Parse(r.EndTime),
                r.SerialCapacity, r.Note, clock.GetUtcNow());
        }
        catch (DomainException e)
        {
            return Error.Validation("invalid_override", e.Message);
        }

        db.ScheduleOverrides.Add(exception);

        var sessions = await db.AppointmentSessions
            .Where(s => s.DoctorId == r.DoctorId && s.SessionDate == r.Date && (r.LocationId == null || s.LocationId == r.LocationId))
            .ToListAsync(ct);
        var affected = 0;
        foreach (var session in sessions)
        {
            var hasBookings = session.BookedCount > 0 || session.LastSerialNo > 0;
            affected += session.BookedCount;
            if (kind == ScheduleOverrideKind.Closed)
            {
                session.Close();
            }
            else if (!hasBookings)
            {
                db.AppointmentSessions.Remove(session); // re-created from the schedule + this exception
            }
        }

        audit.Record("clinic.override_created", exception.OrganizationId, "schedule_override", exception.Id,
            new { date = r.Date, kind = r.Kind, affectedBookings = affected });
        await db.SaveChangesAsync(ct);
        return new OverrideChangeResult(exception.ToDto(), affected);
    }

    /// <summary>Removes the exception; empty future sessions for that date are re-created from the schedule.</summary>
    public async Task<Result<OverrideChangeResult>> DeleteAsync(Guid id, CancellationToken ct)
    {
        var exception = await db.ScheduleOverrides.SingleOrDefaultAsync(e => e.Id == id, ct);
        if (exception is null)
        {
            return Error.NotFound();
        }

        var sessions = await db.AppointmentSessions
            .Where(s => s.DoctorId == exception.DoctorId && s.SessionDate == exception.OverrideDate
                        && (exception.LocationId == null || s.LocationId == exception.LocationId))
            .ToListAsync(ct);
        var kept = 0;
        foreach (var session in sessions)
        {
            if (session.BookedCount == 0 && session.LastSerialNo == 0)
            {
                db.AppointmentSessions.Remove(session);
            }
            else
            {
                kept++;
                if (exception.Kind == ScheduleOverrideKind.Closed)
                {
                    session.Reopen();
                }
            }
        }

        db.ScheduleOverrides.Remove(exception);
        audit.Record("clinic.override_deleted", exception.OrganizationId, "schedule_override", exception.Id);
        await db.SaveChangesAsync(ct);
        return new OverrideChangeResult(null, kept);
    }
}

public sealed class SessionHandlers(IAppDbContext db, SessionPlanner planner, AuditTrail audit)
{
    public async Task<Result<IReadOnlyList<SessionDto>>> ListAsync(DateOnly from, DateOnly to, Guid? doctorId, CancellationToken ct)
    {
        if (to < from || to.DayNumber - from.DayNumber >= SessionPlanner.MaxRangeDays)
        {
            return Error.Validation("invalid_range", "Choose a range of 1 to 31 days.", "to");
        }

        await planner.EnsureAsync(from, to, doctorId, ct);

        var rows = await db.AppointmentSessions
            .Where(s => s.SessionDate >= from && s.SessionDate <= to && (doctorId == null || s.DoctorId == doctorId))
            .Join(db.Doctors, s => s.DoctorId, d => d.Id, (s, d) => new { s, DoctorName = d.Name })
            .Join(db.ClinicLocations, x => x.s.LocationId, l => l.Id, (x, l) => new { x.s, x.DoctorName, LocationName = l.Name })
            .OrderBy(x => x.s.SessionDate).ThenBy(x => x.s.StartTime).ThenBy(x => x.DoctorName)
            .ToListAsync(ct);

        return rows.Select(x => ToDto(x.s, x.DoctorName, x.LocationName)).ToList();
    }

    public async Task<Result> SetOpenAsync(Guid sessionId, bool open, CancellationToken ct)
    {
        var session = await db.AppointmentSessions.SingleOrDefaultAsync(s => s.Id == sessionId, ct);
        if (session is null)
        {
            return Error.NotFound();
        }

        if (open)
        {
            session.Reopen();
        }
        else
        {
            session.Close();
        }

        audit.Record(open ? "clinic.session_reopened" : "clinic.session_closed", session.OrganizationId, "appointment_session", session.Id);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }

    internal static SessionDto ToDto(AppointmentSession s, string doctorName, string locationName) => new(
        s.Id, s.DoctorId, doctorName, s.LocationId, locationName, s.SessionDate, TimeText.Format(s.StartTime),
        TimeText.Format(s.EndTime), s.Capacity, s.BookedCount, s.FreeSeats, HealthcareText.Snake(s.Status),
        s.FeeNew, s.FeeFollowUp, s.FeeReport);
}
