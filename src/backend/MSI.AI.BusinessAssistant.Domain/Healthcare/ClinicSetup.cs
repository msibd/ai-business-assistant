using MSI.AI.BusinessAssistant.Domain.Common;

namespace MSI.AI.BusinessAssistant.Domain.Healthcare;

/// <summary>A chamber or branch where doctors see patients.</summary>
public sealed class ClinicLocation : Entity, ITenantOwned
{
    private ClinicLocation()
    {
    }

    public Guid OrganizationId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string? Address { get; private set; }
    public string? MapUrl { get; private set; }
    public string? Phone { get; private set; }
    public bool IsActive { get; private set; } = true;

    public static ClinicLocation Create(Guid organizationId, string name, string? address, string? mapUrl, string? phone,
        DateTimeOffset now) => new()
    {
        OrganizationId = organizationId,
        Name = name.Trim(),
        Address = address,
        MapUrl = mapUrl,
        Phone = phone,
        CreatedAt = now,
    };

    public void Update(string name, string? address, string? mapUrl, string? phone)
    {
        Name = name.Trim();
        Address = address;
        MapUrl = mapUrl;
        Phone = phone;
    }

    /// <summary>Locations are never hard-deleted: past appointments reference them.</summary>
    public void Deactivate() => IsActive = false;

    public void Activate() => IsActive = true;
}

public sealed class Doctor : Entity, ITenantOwned
{
    private Doctor()
    {
    }

    public Guid OrganizationId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string? Title { get; private set; }
    public string? Qualifications { get; private set; }
    public string? Specialty { get; private set; }
    public bool IsActive { get; private set; } = true;

    public static Doctor Create(Guid organizationId, string name, string? title, string? qualifications, string? specialty,
        DateTimeOffset now) => new()
    {
        OrganizationId = organizationId,
        Name = name.Trim(),
        Title = title,
        Qualifications = qualifications,
        Specialty = specialty,
        CreatedAt = now,
    };

    public void Update(string name, string? title, string? qualifications, string? specialty)
    {
        Name = name.Trim();
        Title = title;
        Qualifications = qualifications;
        Specialty = specialty;
    }

    public void Deactivate() => IsActive = false;

    public void Activate() => IsActive = true;
}

/// <summary>A treatment or service the clinic offers (e.g. scaling, root canal), with a fee range.</summary>
public sealed class ClinicService : Entity, ITenantOwned
{
    private ClinicService()
    {
    }

    public Guid OrganizationId { get; private set; }
    public string Name { get; private set; } = string.Empty;

    /// <summary>Other spellings patients use (Banglish, Bangla), for search and the AI later.</summary>
    public List<string> NameAliases { get; private set; } = [];

    public decimal? FeeFrom { get; private set; }
    public decimal? FeeTo { get; private set; }
    public short? TypicalVisits { get; private set; }
    public bool IsActive { get; private set; } = true;

    public static ClinicService Create(Guid organizationId, string name, IEnumerable<string> aliases, decimal? feeFrom,
        decimal? feeTo, short? typicalVisits, DateTimeOffset now)
    {
        var service = new ClinicService { OrganizationId = organizationId, CreatedAt = now };
        service.Update(name, aliases, feeFrom, feeTo, typicalVisits);
        return service;
    }

    public void Update(string name, IEnumerable<string> aliases, decimal? feeFrom, decimal? feeTo, short? typicalVisits)
    {
        if (feeFrom is < 0 || feeTo is < 0 || (feeFrom is { } from && feeTo is { } to && to < from))
        {
            throw new DomainException("Fee range is invalid.");
        }

        Name = name.Trim();
        NameAliases = [.. aliases.Select(a => a.Trim()).Where(a => a.Length > 0).Distinct()];
        FeeFrom = feeFrom;
        FeeTo = feeTo;
        TypicalVisits = typicalVisits;
    }

    public void Deactivate() => IsActive = false;

    public void Activate() => IsActive = true;
}

/// <summary>Fees charged per visit type; snapshot into sessions and appointments so later changes don't alter bookings.</summary>
public sealed record Fees(decimal? New, decimal? FollowUp, decimal? Report)
{
    public decimal? For(VisitType type) => type switch
    {
        VisitType.New => New,
        VisitType.FollowUp => FollowUp,
        VisitType.Report => Report,
        _ => null,
    };
}

/// <summary>A weekly template: doctor X sees patients at location Y on weekday Z between start and end.</summary>
public sealed class DoctorSchedule : Entity, ITenantOwned
{
    public const int MaxCapacity = 500;

    private DoctorSchedule()
    {
    }

    public Guid OrganizationId { get; private set; }
    public Guid DoctorId { get; private set; }
    public Guid LocationId { get; private set; }
    public DayOfWeek Weekday { get; private set; }
    public TimeOnly StartTime { get; private set; }
    public TimeOnly EndTime { get; private set; }
    public int SerialCapacity { get; private set; }
    public decimal? FeeNew { get; private set; }
    public decimal? FeeFollowUp { get; private set; }
    public decimal? FeeReport { get; private set; }
    public DateOnly ValidFrom { get; private set; }
    public DateOnly? ValidTo { get; private set; }

    public Fees Fees => new(FeeNew, FeeFollowUp, FeeReport);

    public static DoctorSchedule Create(Guid organizationId, Guid doctorId, Guid locationId, DayOfWeek weekday,
        TimeOnly start, TimeOnly end, int capacity, Fees fees, DateOnly validFrom, DateOnly? validTo, DateTimeOffset now)
    {
        var schedule = new DoctorSchedule
        {
            OrganizationId = organizationId,
            DoctorId = doctorId,
            CreatedAt = now,
        };
        schedule.Update(locationId, weekday, start, end, capacity, fees, validFrom, validTo);
        return schedule;
    }

    public void Update(Guid locationId, DayOfWeek weekday, TimeOnly start, TimeOnly end, int capacity, Fees fees,
        DateOnly validFrom, DateOnly? validTo)
    {
        if (end <= start)
        {
            throw new DomainException("A session must end after it starts.");
        }

        if (capacity is < 1 or > MaxCapacity)
        {
            throw new DomainException("Serial capacity must be between 1 and 500.");
        }

        if (validTo is { } to && to < validFrom)
        {
            throw new DomainException("The schedule must end after it starts.");
        }

        if (fees.New is < 0 || fees.FollowUp is < 0 || fees.Report is < 0)
        {
            throw new DomainException("Fees cannot be negative.");
        }

        LocationId = locationId;
        Weekday = weekday;
        StartTime = start;
        EndTime = end;
        SerialCapacity = capacity;
        FeeNew = fees.New;
        FeeFollowUp = fees.FollowUp;
        FeeReport = fees.Report;
        ValidFrom = validFrom;
        ValidTo = validTo;
    }

    public bool AppliesOn(DateOnly date) =>
        date.DayOfWeek == Weekday && date >= ValidFrom && (ValidTo is null || date <= ValidTo);

    /// <summary>True when two schedules of the same doctor could put them in two places at the same time.</summary>
    public bool OverlapsWith(DayOfWeek weekday, TimeOnly start, TimeOnly end, DateOnly validFrom, DateOnly? validTo) =>
        Weekday == weekday
        && StartTime < end && start < EndTime
        && ValidFrom <= (validTo ?? DateOnly.MaxValue) && validFrom <= (ValidTo ?? DateOnly.MaxValue);
}

public enum ScheduleOverrideKind
{
    Closed,
    Changed,
}

/// <summary>Doctor leave, a holiday, or changed hours on one date.</summary>
public sealed class ScheduleOverride : Entity, ITenantOwned
{
    private ScheduleOverride()
    {
    }

    public Guid OrganizationId { get; private set; }
    public Guid DoctorId { get; private set; }

    /// <summary>Null = applies at every location of the doctor.</summary>
    public Guid? LocationId { get; private set; }

    public DateOnly OverrideDate { get; private set; }
    public ScheduleOverrideKind Kind { get; private set; }
    public TimeOnly? StartTime { get; private set; }
    public TimeOnly? EndTime { get; private set; }
    public int? SerialCapacity { get; private set; }
    public string? Note { get; private set; }

    public static ScheduleOverride Create(Guid organizationId, Guid doctorId, Guid? locationId, DateOnly date,
        ScheduleOverrideKind kind, TimeOnly? start, TimeOnly? end, int? capacity, string? note, DateTimeOffset now)
    {
        if (kind == ScheduleOverrideKind.Changed
            && (start is null || end is null || end <= start || capacity is null or < 1 or > DoctorSchedule.MaxCapacity))
        {
            throw new DomainException("Changed hours need a start, an end after it, and a capacity.");
        }

        return new ScheduleOverride
        {
            OrganizationId = organizationId,
            DoctorId = doctorId,
            LocationId = locationId,
            OverrideDate = date,
            Kind = kind,
            StartTime = kind == ScheduleOverrideKind.Changed ? start : null,
            EndTime = kind == ScheduleOverrideKind.Changed ? end : null,
            SerialCapacity = kind == ScheduleOverrideKind.Changed ? capacity : null,
            Note = note,
            CreatedAt = now,
        };
    }

    public bool AppliesTo(Guid doctorId, Guid locationId, DateOnly date) =>
        DoctorId == doctorId && OverrideDate == date && (LocationId is null || LocationId == locationId);
}
