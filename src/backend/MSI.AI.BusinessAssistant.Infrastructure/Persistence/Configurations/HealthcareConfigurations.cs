using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using MSI.AI.BusinessAssistant.Domain.Common;
using MSI.AI.BusinessAssistant.Domain.Healthcare;
using MSI.AI.BusinessAssistant.Domain.Organizations;

namespace MSI.AI.BusinessAssistant.Infrastructure.Persistence.Configurations;

// Healthcare pack tables (DATABASE.md §5.7). Child → parent references use composite tenant FKs
// (organization_id, x_id) → (organization_id, id), so the database itself rejects cross-tenant links.

internal static class TenantKeys
{
    /// <summary>Primary key plus alternate key (organization_id, id) that children reference, and the FK to organizations.</summary>
    public static void HasTenantKey<T>(this EntityTypeBuilder<T> e) where T : Entity, ITenantOwned
    {
        e.HasKey(x => x.Id);
        e.HasAlternateKey(x => new { x.OrganizationId, x.Id });
        e.HasOne<Organization>().WithMany().HasForeignKey(x => x.OrganizationId).OnDelete(DeleteBehavior.Cascade);
    }

    public static PropertyBuilder<decimal?> Money(this PropertyBuilder<decimal?> p) => p.HasPrecision(12, 2);
}

internal sealed class ClinicLocationConfig : IEntityTypeConfiguration<ClinicLocation>
{
    public void Configure(EntityTypeBuilder<ClinicLocation> e)
    {
        e.ToTable("clinic_locations", t => t.HasCheckConstraint("ck_clinic_locations_phone", @"phone IS NULL OR phone ~ '^\+[0-9]{8,15}$'"));
        e.HasTenantKey();
        e.Property(x => x.Name).IsRequired().HasMaxLength(200);
        e.Property(x => x.Address).HasMaxLength(500);
        e.Property(x => x.MapUrl).HasMaxLength(500);
        e.Property(x => x.Phone).HasMaxLength(16);
        e.HasIndex(x => new { x.OrganizationId, x.Name }).IsUnique();
    }
}

internal sealed class DoctorConfig : IEntityTypeConfiguration<Doctor>
{
    public void Configure(EntityTypeBuilder<Doctor> e)
    {
        e.ToTable("doctors");
        e.HasTenantKey();
        e.Property(x => x.Name).IsRequired().HasMaxLength(200);
        e.Property(x => x.Title).HasMaxLength(100);
        e.Property(x => x.Qualifications).HasMaxLength(500);
        e.Property(x => x.Specialty).HasMaxLength(100);
        e.HasIndex(x => new { x.OrganizationId, x.IsActive });
    }
}

internal sealed class ClinicServiceConfig : IEntityTypeConfiguration<ClinicService>
{
    public void Configure(EntityTypeBuilder<ClinicService> e)
    {
        e.ToTable("clinic_services", t =>
        {
            t.HasCheckConstraint("ck_clinic_services_fees", "(fee_from IS NULL OR fee_from >= 0) AND (fee_to IS NULL OR fee_to >= 0) AND (fee_from IS NULL OR fee_to IS NULL OR fee_to >= fee_from)");
            t.HasCheckConstraint("ck_clinic_services_visits", "typical_visits IS NULL OR typical_visits BETWEEN 1 AND 50");
        });
        e.HasTenantKey();
        e.Property(x => x.Name).IsRequired().HasMaxLength(200);
        e.Property(x => x.NameAliases).HasColumnType("text[]");
        e.Property(x => x.FeeFrom).Money();
        e.Property(x => x.FeeTo).Money();
        e.HasIndex(x => x.Name).HasMethod("gin").HasOperators("gin_trgm_ops");
        e.HasIndex(x => new { x.OrganizationId, x.IsActive });
    }
}

internal sealed class DoctorScheduleConfig : IEntityTypeConfiguration<DoctorSchedule>
{
    public void Configure(EntityTypeBuilder<DoctorSchedule> e)
    {
        e.ToTable("doctor_schedules", t =>
        {
            t.HasCheckConstraint("ck_doctor_schedules_weekday", "weekday BETWEEN 0 AND 6");
            t.HasCheckConstraint("ck_doctor_schedules_time", "end_time > start_time");
            t.HasCheckConstraint("ck_doctor_schedules_capacity", "serial_capacity BETWEEN 1 AND 500");
            t.HasCheckConstraint("ck_doctor_schedules_validity", "valid_to IS NULL OR valid_to >= valid_from");
            t.HasCheckConstraint("ck_doctor_schedules_fees", "(fee_new IS NULL OR fee_new >= 0) AND (fee_follow_up IS NULL OR fee_follow_up >= 0) AND (fee_report IS NULL OR fee_report >= 0)");
        });
        e.HasTenantKey();
        e.Property(x => x.Weekday).HasConversion<short>();
        e.Property(x => x.FeeNew).Money();
        e.Property(x => x.FeeFollowUp).Money();
        e.Property(x => x.FeeReport).Money();
        e.Ignore(x => x.Fees);
        e.HasOne<Doctor>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.DoctorId })
            .HasPrincipalKey(d => new { d.OrganizationId, d.Id }).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<ClinicLocation>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.LocationId })
            .HasPrincipalKey(l => new { l.OrganizationId, l.Id }).OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => new { x.OrganizationId, x.DoctorId, x.Weekday });
    }
}

internal sealed class ScheduleOverrideConfig : IEntityTypeConfiguration<ScheduleOverride>
{
    public void Configure(EntityTypeBuilder<ScheduleOverride> e)
    {
        e.ToTable("schedule_overrides", t =>
        {
            t.HasCheckConstraint("ck_schedule_overrides_kind", EnumText.CheckIn<ScheduleOverrideKind>("kind"));
            t.HasCheckConstraint("ck_schedule_overrides_changed",
                "kind = 'closed' OR (start_time IS NOT NULL AND end_time > start_time AND serial_capacity BETWEEN 1 AND 500)");
        });
        e.HasTenantKey();
        e.Property(x => x.Kind).AsSnakeText();
        e.Property(x => x.Note).HasMaxLength(300);
        e.HasOne<Doctor>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.DoctorId })
            .HasPrincipalKey(d => new { d.OrganizationId, d.Id }).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<ClinicLocation>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.LocationId })
            .HasPrincipalKey(l => new { l.OrganizationId, l.Id }).IsRequired(false).OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => new { x.OrganizationId, x.DoctorId, x.OverrideDate });
    }
}

internal sealed class AppointmentSessionConfig : IEntityTypeConfiguration<AppointmentSession>
{
    public void Configure(EntityTypeBuilder<AppointmentSession> e)
    {
        e.ToTable("appointment_sessions", t =>
        {
            t.HasCheckConstraint("ck_sessions_capacity", "capacity >= 0");
            t.HasCheckConstraint("ck_sessions_booked", "booked_count >= 0 AND booked_count <= capacity");
            t.HasCheckConstraint("ck_sessions_serial", "last_serial_no >= booked_count");
            t.HasCheckConstraint("ck_sessions_time", "end_time > start_time");
            t.HasCheckConstraint("ck_sessions_status", EnumText.CheckIn<SessionStatus>("status"));
        });
        e.HasTenantKey();
        e.Property(x => x.Status).AsSnakeText();
        e.Property(x => x.FeeNew).Money();
        e.Property(x => x.FeeFollowUp).Money();
        e.Property(x => x.FeeReport).Money();
        e.Ignore(x => x.Fees);
        e.Ignore(x => x.FreeSeats);
        e.HasOne<Doctor>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.DoctorId })
            .HasPrincipalKey(d => new { d.OrganizationId, d.Id }).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<ClinicLocation>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.LocationId })
            .HasPrincipalKey(l => new { l.OrganizationId, l.Id }).OnDelete(DeleteBehavior.Restrict);
        // Single-column FK on purpose: ON DELETE SET NULL on a composite FK would also null organization_id.
        e.HasOne<DoctorSchedule>().WithMany().HasForeignKey(x => x.ScheduleId).OnDelete(DeleteBehavior.SetNull);
        e.HasIndex(x => new { x.DoctorId, x.LocationId, x.SessionDate, x.StartTime }).IsUnique();
        e.HasIndex(x => new { x.ScheduleId, x.SessionDate });
        e.HasIndex(x => new { x.OrganizationId, x.SessionDate, x.DoctorId });
    }
}

internal sealed class AppointmentConfig : IEntityTypeConfiguration<Appointment>
{
    public void Configure(EntityTypeBuilder<Appointment> e)
    {
        e.ToTable("appointments", t =>
        {
            t.HasCheckConstraint("ck_appointments_phone", @"patient_phone ~ '^\+[0-9]{8,15}$'");
            t.HasCheckConstraint("ck_appointments_age", "patient_age IS NULL OR patient_age BETWEEN 0 AND 130");
            t.HasCheckConstraint("ck_appointments_serial", "serial_no > 0");
            t.HasCheckConstraint("ck_appointments_status", EnumText.CheckIn<AppointmentStatus>("status"));
            t.HasCheckConstraint("ck_appointments_visit_type", EnumText.CheckIn<VisitType>("visit_type"));
            t.HasCheckConstraint("ck_appointments_source", EnumText.CheckIn<AppointmentSource>("source"));
        });
        e.HasTenantKey();
        e.Property(x => x.PatientName).IsRequired().HasMaxLength(Appointment.NameMaxLength);
        e.Property(x => x.PatientPhone).IsRequired().HasMaxLength(16);
        e.Property(x => x.BookingCode).IsRequired().HasMaxLength(8);
        e.Property(x => x.Fee).Money();
        e.Property(x => x.CancelReason).HasMaxLength(Appointment.ReasonMaxLength);
        e.Property(x => x.Status).AsSnakeText();
        e.Property(x => x.VisitType).AsSnakeText();
        e.Property(x => x.Source).AsSnakeText();
        e.Property<uint>("xmin").IsRowVersion();
        e.HasOne<AppointmentSession>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.SessionId })
            .HasPrincipalKey(s => new { s.OrganizationId, s.Id }).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<ClinicService>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.ServiceId })
            .HasPrincipalKey(s => new { s.OrganizationId, s.Id }).IsRequired(false).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<OrganizationMember>().WithMany().HasForeignKey(x => new { x.OrganizationId, x.CreatedByMemberId })
            .HasPrincipalKey(m => new { m.OrganizationId, m.Id }).IsRequired(false).OnDelete(DeleteBehavior.Restrict);
        // Messenger link for AI bookings (customers act only on bookings from their own identity).
        e.HasOne<MSI.AI.BusinessAssistant.Domain.Messaging.CustomerChannelIdentity>().WithMany()
            .HasForeignKey(x => new { x.OrganizationId, x.CustomerIdentityId })
            .HasPrincipalKey(i => new { i.OrganizationId, i.Id }).IsRequired(false).OnDelete(DeleteBehavior.Restrict);
        e.HasOne<MSI.AI.BusinessAssistant.Domain.Messaging.Conversation>().WithMany()
            .HasForeignKey(x => new { x.OrganizationId, x.ConversationId })
            .HasPrincipalKey(c => new { c.OrganizationId, c.Id }).IsRequired(false).OnDelete(DeleteBehavior.Restrict);
        e.HasIndex(x => new { x.OrganizationId, x.CustomerIdentityId }).HasFilter("customer_identity_id IS NOT NULL")
            .HasDatabaseName("ix_appointments_customer_identity");
        e.HasIndex(x => new { x.SessionId, x.SerialNo }).IsUnique();
        e.HasIndex(x => new { x.OrganizationId, x.BookingCode }).IsUnique();
        e.HasIndex(x => new { x.OrganizationId, x.SessionId, x.Status });
    }
}
