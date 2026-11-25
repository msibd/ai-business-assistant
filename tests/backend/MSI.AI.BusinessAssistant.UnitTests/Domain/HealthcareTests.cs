using MSI.AI.BusinessAssistant.Application.Features.Healthcare;
using MSI.AI.BusinessAssistant.Domain.Common;
using MSI.AI.BusinessAssistant.Domain.Healthcare;

namespace MSI.AI.BusinessAssistant.UnitTests.Domain;

public sealed class HealthcareTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 25, 4, 0, 0, TimeSpan.Zero);
    private static readonly Guid Org = Guid.NewGuid();
    private static readonly DateOnly Monday = new(2026, 11, 30);

    private static TimeOnly T(string hhmm) => TimeOnly.Parse(hhmm, System.Globalization.CultureInfo.InvariantCulture);

    private static DoctorSchedule Schedule(DayOfWeek day = DayOfWeek.Monday, string start = "17:00", string end = "21:00",
        int capacity = 20, DateOnly? validTo = null) =>
        DoctorSchedule.Create(Org, Guid.NewGuid(), Guid.NewGuid(), day, T(start), T(end), capacity,
            new Fees(800, 500, 300), new DateOnly(2026, 11, 1), validTo, Now);

    private static AppointmentSession Session(int capacity = 20) =>
        AppointmentSession.FromSchedule(Schedule(capacity: capacity), Monday, null, Now);

    private static Appointment Book(AppointmentSession session, AppointmentSource source = AppointmentSource.Agent,
        VisitType visit = VisitType.New) =>
        Appointment.Book(session, 1, "ABC123", "Rahima Begum", "+8801712345678", 34, visit, null, source, null, Now);

    [Fact]
    public void Schedule_applies_only_on_its_weekday_within_validity()
    {
        var schedule = Schedule(validTo: new DateOnly(2026, 12, 31));

        Assert.True(schedule.AppliesOn(Monday));
        Assert.False(schedule.AppliesOn(Monday.AddDays(1)));
        Assert.False(schedule.AppliesOn(new DateOnly(2027, 1, 4))); // a Monday after valid_to
        Assert.False(schedule.AppliesOn(new DateOnly(2026, 10, 26))); // a Monday before valid_from
    }

    [Theory]
    [InlineData("16:00", "17:00", false)] // ends exactly when the other starts
    [InlineData("16:00", "17:30", true)]
    [InlineData("20:59", "22:00", true)]
    [InlineData("21:00", "22:00", false)]
    public void Overlap_detection_for_the_same_weekday(string start, string end, bool overlaps)
    {
        var schedule = Schedule();
        Assert.Equal(overlaps, schedule.OverlapsWith(DayOfWeek.Monday, T(start), T(end),
            new DateOnly(2026, 11, 1), null));
        Assert.False(schedule.OverlapsWith(DayOfWeek.Tuesday, T(start), T(end),
            new DateOnly(2026, 11, 1), null));
    }

    [Fact]
    public void Schedule_rejects_invalid_times_and_capacity()
    {
        Assert.Throws<DomainException>(() => Schedule(start: "21:00", end: "17:00"));
        Assert.Throws<DomainException>(() => Schedule(capacity: 0));
        Assert.Throws<DomainException>(() => Schedule(capacity: 501));
    }

    [Fact]
    public void Session_copies_template_and_fees()
    {
        var session = Session(capacity: 15);

        Assert.Equal(T("17:00"), session.StartTime);
        Assert.Equal(15, session.Capacity);
        Assert.Equal(15, session.FreeSeats);
        Assert.Equal(800m, session.Fees.For(VisitType.New));
        Assert.Equal(300m, session.Fees.For(VisitType.Report));
        Assert.Equal(SessionStatus.Open, session.Status);
    }

    [Fact]
    public void Override_closed_creates_a_closed_session_and_changed_hours_replace_the_template()
    {
        var schedule = Schedule();
        var closed = ScheduleOverride.Create(Org, schedule.DoctorId, null, Monday, ScheduleOverrideKind.Closed, null, null, null, "Eid", Now);
        var changed = ScheduleOverride.Create(Org, schedule.DoctorId, null, Monday, ScheduleOverrideKind.Changed,
            T("10:00"), T("13:00"), 8, null, Now);

        var closedSession = AppointmentSession.FromSchedule(schedule, Monday, closed, Now);
        var changedSession = AppointmentSession.FromSchedule(schedule, Monday, changed, Now);

        Assert.Equal(SessionStatus.Closed, closedSession.Status);
        Assert.Equal(0, closedSession.FreeSeats);
        Assert.Equal(T("10:00"), changedSession.StartTime);
        Assert.Equal(8, changedSession.Capacity);
    }

    [Fact]
    public void Changed_override_needs_valid_hours_and_capacity() =>
        Assert.Throws<DomainException>(() => ScheduleOverride.Create(Org, Guid.NewGuid(), null, Monday,
            ScheduleOverrideKind.Changed, T("13:00"), T("10:00"), 5, null, Now));

    [Fact]
    public void Appointment_takes_the_fee_for_its_visit_type()
    {
        var session = Session();
        Assert.Equal(500m, Book(session, visit: VisitType.FollowUp).Fee);
    }

    [Fact]
    public void Walk_in_starts_as_arrived_and_booking_starts_as_booked()
    {
        var session = Session();
        Assert.Equal(AppointmentStatus.Arrived, Book(session, AppointmentSource.WalkIn).Status);
        Assert.Equal(AppointmentStatus.Booked, Book(session).Status);
    }

    [Fact]
    public void Status_flow_booked_arrived_seen_and_final_states_are_final()
    {
        var appointment = Book(Session());
        appointment.MarkArrived(Now);
        appointment.MarkSeen(Now);

        Assert.Equal(AppointmentStatus.Seen, appointment.Status);
        Assert.Throws<DomainException>(() => appointment.Cancel(null, Now));
        Assert.Throws<DomainException>(() => appointment.MarkNoShow(Now));
    }

    [Fact]
    public void No_show_only_from_booked_and_cancel_records_reason()
    {
        var noShow = Book(Session());
        noShow.MarkNoShow(Now);
        Assert.Throws<DomainException>(() => noShow.MarkArrived(Now));

        var cancelled = Book(Session());
        cancelled.Cancel("Patient called", Now);
        Assert.Equal(AppointmentStatus.Cancelled, cancelled.Status);
        Assert.Equal("Patient called", cancelled.CancelReason);
        Assert.False(cancelled.HoldsSeat);
    }

    [Fact]
    public void Reschedule_moves_serial_and_fee_and_keeps_booking_code()
    {
        var appointment = Book(Session());
        var target = AppointmentSession.FromSchedule(
            DoctorSchedule.Create(Org, Guid.NewGuid(), Guid.NewGuid(), DayOfWeek.Monday, T("09:00"),
                T("12:00"), 10, new Fees(1000, 600, 300), new DateOnly(2026, 11, 1), null, Now),
            Monday, null, Now);

        appointment.MoveTo(target, 7, Now);

        Assert.Equal(target.Id, appointment.SessionId);
        Assert.Equal(7, appointment.SerialNo);
        Assert.Equal(1000m, appointment.Fee);
        Assert.Equal("ABC123", appointment.BookingCode);
    }

    [Theory]
    [InlineData("01712345678", "+8801712345678")]
    [InlineData("+8801712345678", "+8801712345678")]
    [InlineData("8801912345678", "+8801912345678")]
    [InlineData("017-1234-5678", "+8801712345678")]
    [InlineData("01212345678", null)] // 012 is not a mobile operator
    [InlineData("0171234567", null)] // too short
    [InlineData("+911712345678", null)]
    public void Bangladesh_phone_normalization(string input, string? expected) =>
        Assert.Equal(expected, BangladeshPhone.Normalize(input));

    [Fact]
    public void Booking_codes_are_six_unambiguous_characters()
    {
        var codes = Enumerable.Range(0, 500).Select(_ => BookingCodes.New()).ToList();
        Assert.All(codes, c => Assert.Matches("^[0-9A-HJKMNP-TV-Z]{6}$", c));
        Assert.True(codes.Distinct().Count() > 490);
    }
}
