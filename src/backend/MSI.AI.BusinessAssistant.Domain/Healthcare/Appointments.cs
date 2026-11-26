using MSI.AI.BusinessAssistant.Domain.Common;

namespace MSI.AI.BusinessAssistant.Domain.Healthcare;

public enum SessionStatus
{
    Open,
    Closed,
    Cancelled,
}

/// <summary>
/// One concrete session on one date (generated from a schedule). Holds the serial counter.
/// Booking increments <see cref="BookedCount"/> and <see cref="LastSerialNo"/> atomically in the database
/// (see ISerialAllocator); the CHECK constraint booked_count &lt;= capacity is the last line of defence.
/// </summary>
public sealed class AppointmentSession : Entity, ITenantOwned
{
    private AppointmentSession()
    {
    }

    public Guid OrganizationId { get; private set; }
    public Guid DoctorId { get; private set; }
    public Guid LocationId { get; private set; }
    public Guid? ScheduleId { get; private set; }
    public DateOnly SessionDate { get; private set; }
    public TimeOnly StartTime { get; private set; }
    public TimeOnly EndTime { get; private set; }
    public int Capacity { get; private set; }
    public int BookedCount { get; private set; }
    public int LastSerialNo { get; private set; }
    public decimal? FeeNew { get; private set; }
    public decimal? FeeFollowUp { get; private set; }
    public decimal? FeeReport { get; private set; }
    public SessionStatus Status { get; private set; } = SessionStatus.Open;

    public Fees Fees => new(FeeNew, FeeFollowUp, FeeReport);

    public int FreeSeats => Status == SessionStatus.Open ? Math.Max(0, Capacity - BookedCount) : 0;

    public static AppointmentSession FromSchedule(DoctorSchedule schedule, DateOnly date, ScheduleOverride? exception,
        DateTimeOffset now)
    {
        var changed = exception?.Kind == ScheduleOverrideKind.Changed;
        return new AppointmentSession
        {
            OrganizationId = schedule.OrganizationId,
            DoctorId = schedule.DoctorId,
            LocationId = schedule.LocationId,
            ScheduleId = schedule.Id,
            SessionDate = date,
            StartTime = changed ? exception!.StartTime!.Value : schedule.StartTime,
            EndTime = changed ? exception!.EndTime!.Value : schedule.EndTime,
            Capacity = changed ? exception!.SerialCapacity!.Value : schedule.SerialCapacity,
            FeeNew = schedule.FeeNew,
            FeeFollowUp = schedule.FeeFollowUp,
            FeeReport = schedule.FeeReport,
            Status = exception?.Kind == ScheduleOverrideKind.Closed ? SessionStatus.Closed : SessionStatus.Open,
            CreatedAt = now,
        };
    }

    /// <summary>Stops new bookings (existing serials stay).</summary>
    public void Close()
    {
        if (Status == SessionStatus.Open)
        {
            Status = SessionStatus.Closed;
        }
    }

    public void Reopen()
    {
        if (Status == SessionStatus.Closed)
        {
            Status = SessionStatus.Open;
        }
    }
}

public enum VisitType
{
    New,
    FollowUp,
    Report,
}

public enum AppointmentStatus
{
    Booked,
    Arrived,
    Seen,
    NoShow,
    Cancelled,
}

public enum AppointmentSource
{
    Ai,
    Agent,
    WalkIn,
}

/// <summary>
/// A serial for one patient in one session. Stores only administrative data (no symptoms, diagnosis or
/// prescriptions — data minimization). The patient may be someone other than the person who booked.
/// </summary>
public sealed class Appointment : Entity, ITenantOwned
{
    public const int NameMaxLength = 200;
    public const int ReasonMaxLength = 300;

    private Appointment()
    {
    }

    public Guid OrganizationId { get; private set; }
    public Guid SessionId { get; private set; }

    /// <summary>
    /// The Messenger identity that booked (AI bookings). Customers may view, cancel or move only appointments
    /// booked from their own identity.
    /// </summary>
    public Guid? CustomerIdentityId { get; private set; }

    public Guid? ConversationId { get; private set; }

    public string PatientName { get; private set; } = string.Empty;
    public string PatientPhone { get; private set; } = string.Empty;
    public short? PatientAge { get; private set; }
    public VisitType VisitType { get; private set; }
    public Guid? ServiceId { get; private set; }
    public int SerialNo { get; private set; }
    public string BookingCode { get; private set; } = string.Empty;
    public decimal? Fee { get; private set; }
    public AppointmentStatus Status { get; private set; } = AppointmentStatus.Booked;
    public AppointmentSource Source { get; private set; }
    public Guid? CreatedByMemberId { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }
    public string? CancelReason { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public static Appointment Book(AppointmentSession session, int serialNo, string bookingCode, string patientName,
        string patientPhone, short? patientAge, VisitType visitType, Guid? serviceId, AppointmentSource source,
        Guid? createdByMemberId, DateTimeOffset now, Guid? customerIdentityId = null, Guid? conversationId = null)
    {
        if (string.IsNullOrWhiteSpace(patientName) || patientName.Length > NameMaxLength)
        {
            throw new DomainException("Patient name is required.");
        }

        return new Appointment
        {
            OrganizationId = session.OrganizationId,
            SessionId = session.Id,
            PatientName = patientName.Trim(),
            PatientPhone = patientPhone,
            PatientAge = patientAge,
            VisitType = visitType,
            ServiceId = serviceId,
            SerialNo = serialNo,
            BookingCode = bookingCode,
            Fee = session.Fees.For(visitType),
            Source = source,
            CreatedByMemberId = createdByMemberId,
            CustomerIdentityId = customerIdentityId,
            ConversationId = conversationId,
            Status = source == AppointmentSource.WalkIn ? AppointmentStatus.Arrived : AppointmentStatus.Booked,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    public bool HoldsSeat => Status is not AppointmentStatus.Cancelled;

    public void MarkArrived(DateTimeOffset now) => Transition(AppointmentStatus.Booked, AppointmentStatus.Arrived, now);

    public void MarkSeen(DateTimeOffset now)
    {
        if (Status is not (AppointmentStatus.Booked or AppointmentStatus.Arrived))
        {
            throw new DomainException("Only a booked or arrived patient can be marked as seen.");
        }

        Status = AppointmentStatus.Seen;
        UpdatedAt = now;
    }

    public void MarkNoShow(DateTimeOffset now) => Transition(AppointmentStatus.Booked, AppointmentStatus.NoShow, now);

    /// <summary>Cancels a booking that has not happened yet. The caller frees the seat in the session.</summary>
    public void Cancel(string? reason, DateTimeOffset now)
    {
        if (Status is not (AppointmentStatus.Booked or AppointmentStatus.Arrived))
        {
            throw new DomainException("Only an upcoming appointment can be cancelled.");
        }

        Status = AppointmentStatus.Cancelled;
        CancelReason = reason is { Length: > ReasonMaxLength } ? reason[..ReasonMaxLength] : reason;
        CancelledAt = now;
        UpdatedAt = now;
    }

    /// <summary>Moves the booking to another session with a new serial; the booking code stays the same.</summary>
    public void MoveTo(AppointmentSession session, int serialNo, DateTimeOffset now)
    {
        if (Status != AppointmentStatus.Booked)
        {
            throw new DomainException("Only a booked appointment can be rescheduled.");
        }

        SessionId = session.Id;
        SerialNo = serialNo;
        Fee = session.Fees.For(VisitType);
        UpdatedAt = now;
    }

    private void Transition(AppointmentStatus from, AppointmentStatus to, DateTimeOffset now)
    {
        if (Status != from)
        {
            throw new DomainException($"Cannot change an appointment from {Status} to {to}.");
        }

        Status = to;
        UpdatedAt = now;
    }
}
