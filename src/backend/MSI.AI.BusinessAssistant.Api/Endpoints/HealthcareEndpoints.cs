using MSI.AI.BusinessAssistant.Application.Features.Healthcare;
using MSI.AI.BusinessAssistant.Domain.Organizations;

namespace MSI.AI.BusinessAssistant.Api.Endpoints;

/// <summary>
/// Healthcare pack (dental clinics + doctor chambers). Roles: setup = Admin, bookings and queue = Agent,
/// reading = Viewer. Every route is under /orgs/{orgId}, so TenantAccess runs first.
/// </summary>
internal static class HealthcareEndpoints
{
    public static void MapHealthcareEndpoints(this RouteGroupBuilder api)
    {
        var org = api.MapGroup("/orgs/{orgId:guid}").RequireAuthorization().WithTags("Healthcare");
        var clinic = org.MapGroup("/clinic");

        // Locations (chambers)
        clinic.MapGet("/locations", async (LocationHandlers h, CancellationToken ct) => (await h.ListAsync(ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Viewer);
        clinic.MapPost("/locations", async (LocationRequest r, LocationHandlers h, CancellationToken ct) => (await h.CreateAsync(r, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin).Validate<LocationRequest>();
        clinic.MapPut("/locations/{id:guid}", async (Guid id, LocationRequest r, LocationHandlers h, CancellationToken ct) => (await h.UpdateAsync(id, r, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin).Validate<LocationRequest>();
        clinic.MapPost("/locations/{id:guid}/deactivate", async (Guid id, LocationHandlers h, CancellationToken ct) => (await h.SetActiveAsync(id, false, ct)).NoContentOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin);
        clinic.MapPost("/locations/{id:guid}/activate", async (Guid id, LocationHandlers h, CancellationToken ct) => (await h.SetActiveAsync(id, true, ct)).NoContentOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin);

        // Doctors
        clinic.MapGet("/doctors", async (DoctorHandlers h, CancellationToken ct) => (await h.ListAsync(ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Viewer);
        clinic.MapPost("/doctors", async (DoctorRequest r, DoctorHandlers h, CancellationToken ct) => (await h.CreateAsync(r, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin).Validate<DoctorRequest>();
        clinic.MapPut("/doctors/{id:guid}", async (Guid id, DoctorRequest r, DoctorHandlers h, CancellationToken ct) => (await h.UpdateAsync(id, r, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin).Validate<DoctorRequest>();
        clinic.MapPost("/doctors/{id:guid}/deactivate", async (Guid id, DoctorHandlers h, CancellationToken ct) => (await h.SetActiveAsync(id, false, ct)).NoContentOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin);
        clinic.MapPost("/doctors/{id:guid}/activate", async (Guid id, DoctorHandlers h, CancellationToken ct) => (await h.SetActiveAsync(id, true, ct)).NoContentOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin);

        // Services
        clinic.MapGet("/services", async (ServiceHandlers h, CancellationToken ct) => (await h.ListAsync(ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Viewer);
        clinic.MapPost("/services", async (ServiceRequest r, ServiceHandlers h, CancellationToken ct) => (await h.CreateAsync(r, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin).Validate<ServiceRequest>();
        clinic.MapPut("/services/{id:guid}", async (Guid id, ServiceRequest r, ServiceHandlers h, CancellationToken ct) => (await h.UpdateAsync(id, r, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin).Validate<ServiceRequest>();
        clinic.MapPost("/services/{id:guid}/deactivate", async (Guid id, ServiceHandlers h, CancellationToken ct) => (await h.SetActiveAsync(id, false, ct)).NoContentOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin);
        clinic.MapPost("/services/{id:guid}/activate", async (Guid id, ServiceHandlers h, CancellationToken ct) => (await h.SetActiveAsync(id, true, ct)).NoContentOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin);

        // Weekly schedules
        clinic.MapGet("/doctors/{doctorId:guid}/schedules", async (Guid doctorId, ScheduleHandlers h, CancellationToken ct) => (await h.ListAsync(doctorId, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Viewer);
        clinic.MapPost("/doctors/{doctorId:guid}/schedules", async (Guid doctorId, ScheduleRequest r, ScheduleHandlers h, CancellationToken ct) => (await h.CreateAsync(doctorId, r, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin).Validate<ScheduleRequest>();
        clinic.MapPut("/doctors/{doctorId:guid}/schedules/{scheduleId:guid}", async (Guid doctorId, Guid scheduleId, ScheduleRequest r, ScheduleHandlers h, CancellationToken ct) => (await h.UpdateAsync(doctorId, scheduleId, r, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin).Validate<ScheduleRequest>();
        clinic.MapDelete("/doctors/{doctorId:guid}/schedules/{scheduleId:guid}", async (Guid doctorId, Guid scheduleId, ScheduleHandlers h, CancellationToken ct) => (await h.DeleteAsync(doctorId, scheduleId, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin);

        // Leave / changed hours
        clinic.MapGet("/overrides", async (DateOnly? from, OverrideHandlers h, CancellationToken ct) => (await h.ListAsync(from, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Viewer);
        clinic.MapPost("/overrides", async (OverrideRequest r, OverrideHandlers h, CancellationToken ct) => (await h.CreateAsync(r, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin).Validate<OverrideRequest>();
        clinic.MapDelete("/overrides/{id:guid}", async (Guid id, OverrideHandlers h, CancellationToken ct) => (await h.DeleteAsync(id, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Admin);

        // Sessions (generated on demand from schedules)
        clinic.MapGet("/sessions", async (DateOnly from, DateOnly? to, Guid? doctorId, SessionHandlers h, CancellationToken ct) =>
                (await h.ListAsync(from, to ?? from, doctorId, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Viewer);
        clinic.MapPost("/sessions/{id:guid}/close", async (Guid id, SessionHandlers h, CancellationToken ct) => (await h.SetOpenAsync(id, false, ct)).NoContentOrProblem())
            .RequireOrganizationRole(OrganizationRole.Agent);
        clinic.MapPost("/sessions/{id:guid}/reopen", async (Guid id, SessionHandlers h, CancellationToken ct) => (await h.SetOpenAsync(id, true, ct)).NoContentOrProblem())
            .RequireOrganizationRole(OrganizationRole.Agent);

        // Appointments (serials)
        var appointments = org.MapGroup("/appointments");
        appointments.MapGet("/", async (DateOnly date, Guid? doctorId, string? status, AppointmentHandlers h, CancellationToken ct) =>
                (await h.ListForDateAsync(date, doctorId, status, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Viewer);
        appointments.MapGet("/{id:guid}", async (Guid id, AppointmentHandlers h, CancellationToken ct) => (await h.GetAsync(id, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Viewer);
        appointments.MapPost("/", async (BookAppointmentRequest r, AppointmentHandlers h, CancellationToken ct) =>
            {
                var result = await h.BookAsync(r, ct);
                return result.IsSuccess ? TypedResults.Created($"appointments/{result.Value.Id}", result.Value) : result.ToProblem();
            })
            .RequireOrganizationRole(OrganizationRole.Agent).Validate<BookAppointmentRequest>();
        appointments.MapPost("/{id:guid}/arrived", async (Guid id, AppointmentHandlers h, CancellationToken ct) => (await h.MarkArrivedAsync(id, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Agent);
        appointments.MapPost("/{id:guid}/seen", async (Guid id, AppointmentHandlers h, CancellationToken ct) => (await h.MarkSeenAsync(id, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Agent);
        appointments.MapPost("/{id:guid}/no-show", async (Guid id, AppointmentHandlers h, CancellationToken ct) => (await h.MarkNoShowAsync(id, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Agent);
        appointments.MapPost("/{id:guid}/cancel", async (Guid id, CancelAppointmentRequest r, AppointmentHandlers h, CancellationToken ct) => (await h.CancelAsync(id, r, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Agent).Validate<CancelAppointmentRequest>();
        appointments.MapPost("/{id:guid}/reschedule", async (Guid id, RescheduleRequest r, AppointmentHandlers h, CancellationToken ct) => (await h.RescheduleAsync(id, r, ct)).OkOrProblem())
            .RequireOrganizationRole(OrganizationRole.Agent).Validate<RescheduleRequest>();
    }
}
