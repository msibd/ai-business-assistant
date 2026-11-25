using FluentValidation;
using Microsoft.EntityFrameworkCore;
using MSI.AI.BusinessAssistant.Application.Abstractions;
using MSI.AI.BusinessAssistant.Application.Common;
using MSI.AI.BusinessAssistant.Domain.Healthcare;

namespace MSI.AI.BusinessAssistant.Application.Features.Healthcare;

// Clinic setup: locations (chambers), doctors and services. All run after TenantAccess (tenant set).
// Nothing here is hard-deleted: past appointments reference these rows, so "delete" deactivates.

public sealed record LocationRequest(string Name, string? Address, string? MapUrl, string? Phone);

public sealed record LocationDto(Guid Id, string Name, string? Address, string? MapUrl, string? Phone, bool IsActive);

public sealed record DoctorRequest(string Name, string? Title, string? Qualifications, string? Specialty);

public sealed record DoctorDto(Guid Id, string Name, string? Title, string? Qualifications, string? Specialty, bool IsActive);

public sealed record ServiceRequest(string Name, IReadOnlyList<string>? Aliases, decimal? FeeFrom, decimal? FeeTo, short? TypicalVisits);

public sealed record ServiceDto(Guid Id, string Name, IReadOnlyList<string> Aliases, decimal? FeeFrom, decimal? FeeTo,
    short? TypicalVisits, bool IsActive);

public sealed class LocationRequestValidator : AbstractValidator<LocationRequest>
{
    public LocationRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Address).MaximumLength(500);
        RuleFor(x => x.MapUrl).MaximumLength(500)
            .Must(u => u is null || (Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps))
            .WithMessage("Use a full https:// link.");
        RuleFor(x => x.Phone).Must(p => p is null || BangladeshPhone.Normalize(p) is not null)
            .WithMessage("Use a Bangladeshi mobile number, e.g. 01712345678.");
    }
}

public sealed class DoctorRequestValidator : AbstractValidator<DoctorRequest>
{
    public DoctorRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Title).MaximumLength(100);
        RuleFor(x => x.Qualifications).MaximumLength(500);
        RuleFor(x => x.Specialty).MaximumLength(100);
    }
}

public sealed class ServiceRequestValidator : AbstractValidator<ServiceRequest>
{
    public ServiceRequestValidator()
    {
        RuleFor(x => x.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Aliases).Must(a => a is null || a.Count <= 20).WithMessage("At most 20 other names.");
        RuleForEach(x => x.Aliases).NotEmpty().MaximumLength(100);
        RuleFor(x => x.FeeFrom).GreaterThanOrEqualTo(0).LessThanOrEqualTo(10_000_000);
        RuleFor(x => x.FeeTo).GreaterThanOrEqualTo(0).LessThanOrEqualTo(10_000_000);
        RuleFor(x => x).Must(x => x.FeeFrom is null || x.FeeTo is null || x.FeeTo >= x.FeeFrom)
            .WithName("FeeTo").WithMessage("The upper fee must not be lower than the lower fee.");
        RuleFor(x => x.TypicalVisits).InclusiveBetween((short)1, (short)50);
    }
}

internal static class SetupMapping
{
    public static LocationDto ToDto(this ClinicLocation l) => new(l.Id, l.Name, l.Address, l.MapUrl, l.Phone, l.IsActive);

    public static DoctorDto ToDto(this Doctor d) => new(d.Id, d.Name, d.Title, d.Qualifications, d.Specialty, d.IsActive);

    public static ServiceDto ToDto(this ClinicService s) =>
        new(s.Id, s.Name, s.NameAliases, s.FeeFrom, s.FeeTo, s.TypicalVisits, s.IsActive);
}

public sealed class LocationHandlers(IAppDbContext db, ITenantContext tenant, AuditTrail audit, TimeProvider clock)
{
    public async Task<Result<IReadOnlyList<LocationDto>>> ListAsync(CancellationToken ct) =>
        await db.ClinicLocations.OrderByDescending(l => l.IsActive).ThenBy(l => l.Name)
            .Select(l => new LocationDto(l.Id, l.Name, l.Address, l.MapUrl, l.Phone, l.IsActive)).ToListAsync(ct);

    public async Task<Result<LocationDto>> CreateAsync(LocationRequest r, CancellationToken ct)
    {
        var location = ClinicLocation.Create(tenant.OrganizationId!.Value, r.Name, r.Address, r.MapUrl,
            BangladeshPhone.Normalize(r.Phone), clock.GetUtcNow());
        db.ClinicLocations.Add(location);
        audit.Record("clinic.location_created", location.OrganizationId, "clinic_location", location.Id, new { location.Name });
        await db.SaveChangesAsync(ct);
        return location.ToDto();
    }

    public async Task<Result<LocationDto>> UpdateAsync(Guid id, LocationRequest r, CancellationToken ct)
    {
        var location = await db.ClinicLocations.SingleOrDefaultAsync(l => l.Id == id, ct);
        if (location is null)
        {
            return Error.NotFound();
        }

        location.Update(r.Name, r.Address, r.MapUrl, BangladeshPhone.Normalize(r.Phone));
        audit.Record("clinic.location_updated", location.OrganizationId, "clinic_location", location.Id);
        await db.SaveChangesAsync(ct);
        return location.ToDto();
    }

    public async Task<Result> SetActiveAsync(Guid id, bool active, CancellationToken ct)
    {
        var location = await db.ClinicLocations.SingleOrDefaultAsync(l => l.Id == id, ct);
        if (location is null)
        {
            return Error.NotFound();
        }

        if (active)
        {
            location.Activate();
        }
        else
        {
            location.Deactivate();
        }

        audit.Record(active ? "clinic.location_activated" : "clinic.location_deactivated", location.OrganizationId,
            "clinic_location", location.Id);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

public sealed class DoctorHandlers(IAppDbContext db, ITenantContext tenant, AuditTrail audit, TimeProvider clock)
{
    public async Task<Result<IReadOnlyList<DoctorDto>>> ListAsync(CancellationToken ct) =>
        await db.Doctors.OrderByDescending(d => d.IsActive).ThenBy(d => d.Name)
            .Select(d => new DoctorDto(d.Id, d.Name, d.Title, d.Qualifications, d.Specialty, d.IsActive)).ToListAsync(ct);

    public async Task<Result<DoctorDto>> CreateAsync(DoctorRequest r, CancellationToken ct)
    {
        var doctor = Doctor.Create(tenant.OrganizationId!.Value, r.Name, r.Title, r.Qualifications, r.Specialty, clock.GetUtcNow());
        db.Doctors.Add(doctor);
        audit.Record("clinic.doctor_created", doctor.OrganizationId, "doctor", doctor.Id, new { doctor.Name });
        await db.SaveChangesAsync(ct);
        return doctor.ToDto();
    }

    public async Task<Result<DoctorDto>> UpdateAsync(Guid id, DoctorRequest r, CancellationToken ct)
    {
        var doctor = await db.Doctors.SingleOrDefaultAsync(d => d.Id == id, ct);
        if (doctor is null)
        {
            return Error.NotFound();
        }

        doctor.Update(r.Name, r.Title, r.Qualifications, r.Specialty);
        audit.Record("clinic.doctor_updated", doctor.OrganizationId, "doctor", doctor.Id);
        await db.SaveChangesAsync(ct);
        return doctor.ToDto();
    }

    public async Task<Result> SetActiveAsync(Guid id, bool active, CancellationToken ct)
    {
        var doctor = await db.Doctors.SingleOrDefaultAsync(d => d.Id == id, ct);
        if (doctor is null)
        {
            return Error.NotFound();
        }

        if (active)
        {
            doctor.Activate();
        }
        else
        {
            doctor.Deactivate();
        }

        audit.Record(active ? "clinic.doctor_activated" : "clinic.doctor_deactivated", doctor.OrganizationId, "doctor", doctor.Id);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}

public sealed class ServiceHandlers(IAppDbContext db, ITenantContext tenant, AuditTrail audit, TimeProvider clock)
{
    public async Task<Result<IReadOnlyList<ServiceDto>>> ListAsync(CancellationToken ct)
    {
        var services = await db.ClinicServices.OrderByDescending(s => s.IsActive).ThenBy(s => s.Name).ToListAsync(ct);
        return services.Select(s => s.ToDto()).ToList();
    }

    public async Task<Result<ServiceDto>> CreateAsync(ServiceRequest r, CancellationToken ct)
    {
        var service = ClinicService.Create(tenant.OrganizationId!.Value, r.Name, r.Aliases ?? [], r.FeeFrom, r.FeeTo,
            r.TypicalVisits, clock.GetUtcNow());
        db.ClinicServices.Add(service);
        audit.Record("clinic.service_created", service.OrganizationId, "clinic_service", service.Id, new { service.Name });
        await db.SaveChangesAsync(ct);
        return service.ToDto();
    }

    public async Task<Result<ServiceDto>> UpdateAsync(Guid id, ServiceRequest r, CancellationToken ct)
    {
        var service = await db.ClinicServices.SingleOrDefaultAsync(s => s.Id == id, ct);
        if (service is null)
        {
            return Error.NotFound();
        }

        service.Update(r.Name, r.Aliases ?? [], r.FeeFrom, r.FeeTo, r.TypicalVisits);
        audit.Record("clinic.service_updated", service.OrganizationId, "clinic_service", service.Id);
        await db.SaveChangesAsync(ct);
        return service.ToDto();
    }

    public async Task<Result> SetActiveAsync(Guid id, bool active, CancellationToken ct)
    {
        var service = await db.ClinicServices.SingleOrDefaultAsync(s => s.Id == id, ct);
        if (service is null)
        {
            return Error.NotFound();
        }

        if (active)
        {
            service.Activate();
        }
        else
        {
            service.Deactivate();
        }

        audit.Record(active ? "clinic.service_activated" : "clinic.service_deactivated", service.OrganizationId,
            "clinic_service", service.Id);
        await db.SaveChangesAsync(ct);
        return Result.Success();
    }
}
