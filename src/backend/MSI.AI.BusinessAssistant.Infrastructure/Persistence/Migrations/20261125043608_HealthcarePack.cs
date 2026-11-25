using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MSI.AI.BusinessAssistant.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HealthcarePack : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "clinic_locations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    address = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    map_url = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    phone = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_clinic_locations", x => x.id);
                    table.UniqueConstraint("ak_clinic_locations_organization_id_id", x => new { x.organization_id, x.id });
                    table.CheckConstraint("ck_clinic_locations_phone", "phone IS NULL OR phone ~ '^\\+[0-9]{8,15}$'");
                    table.ForeignKey(
                        name: "fk_clinic_locations_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "clinic_services",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    name_aliases = table.Column<List<string>>(type: "text[]", nullable: false),
                    fee_from = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    fee_to = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    typical_visits = table.Column<short>(type: "smallint", nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_clinic_services", x => x.id);
                    table.UniqueConstraint("ak_clinic_services_organization_id_id", x => new { x.organization_id, x.id });
                    table.CheckConstraint("ck_clinic_services_fees", "(fee_from IS NULL OR fee_from >= 0) AND (fee_to IS NULL OR fee_to >= 0) AND (fee_from IS NULL OR fee_to IS NULL OR fee_to >= fee_from)");
                    table.CheckConstraint("ck_clinic_services_visits", "typical_visits IS NULL OR typical_visits BETWEEN 1 AND 50");
                    table.ForeignKey(
                        name: "fk_clinic_services_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "doctors",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    title = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    qualifications = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    specialty = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    is_active = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_doctors", x => x.id);
                    table.UniqueConstraint("ak_doctors_organization_id_id", x => new { x.organization_id, x.id });
                    table.ForeignKey(
                        name: "fk_doctors_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "doctor_schedules",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    doctor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    location_id = table.Column<Guid>(type: "uuid", nullable: false),
                    weekday = table.Column<short>(type: "smallint", nullable: false),
                    start_time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    end_time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    serial_capacity = table.Column<int>(type: "integer", nullable: false),
                    fee_new = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    fee_follow_up = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    fee_report = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    valid_from = table.Column<DateOnly>(type: "date", nullable: false),
                    valid_to = table.Column<DateOnly>(type: "date", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_doctor_schedules", x => x.id);
                    table.UniqueConstraint("ak_doctor_schedules_organization_id_id", x => new { x.organization_id, x.id });
                    table.CheckConstraint("ck_doctor_schedules_capacity", "serial_capacity BETWEEN 1 AND 500");
                    table.CheckConstraint("ck_doctor_schedules_fees", "(fee_new IS NULL OR fee_new >= 0) AND (fee_follow_up IS NULL OR fee_follow_up >= 0) AND (fee_report IS NULL OR fee_report >= 0)");
                    table.CheckConstraint("ck_doctor_schedules_time", "end_time > start_time");
                    table.CheckConstraint("ck_doctor_schedules_validity", "valid_to IS NULL OR valid_to >= valid_from");
                    table.CheckConstraint("ck_doctor_schedules_weekday", "weekday BETWEEN 0 AND 6");
                    table.ForeignKey(
                        name: "fk_doctor_schedules_clinic_locations_organization_id_location_",
                        columns: x => new { x.organization_id, x.location_id },
                        principalTable: "clinic_locations",
                        principalColumns: new[] { "organization_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_doctor_schedules_doctors_organization_id_doctor_id",
                        columns: x => new { x.organization_id, x.doctor_id },
                        principalTable: "doctors",
                        principalColumns: new[] { "organization_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_doctor_schedules_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "schedule_overrides",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    doctor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    location_id = table.Column<Guid>(type: "uuid", nullable: true),
                    override_date = table.Column<DateOnly>(type: "date", nullable: false),
                    kind = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    start_time = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    end_time = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    serial_capacity = table.Column<int>(type: "integer", nullable: true),
                    note = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_schedule_overrides", x => x.id);
                    table.UniqueConstraint("ak_schedule_overrides_organization_id_id", x => new { x.organization_id, x.id });
                    table.CheckConstraint("ck_schedule_overrides_changed", "kind = 'closed' OR (start_time IS NOT NULL AND end_time > start_time AND serial_capacity BETWEEN 1 AND 500)");
                    table.CheckConstraint("ck_schedule_overrides_kind", "kind IN ('closed', 'changed')");
                    table.ForeignKey(
                        name: "fk_schedule_overrides_clinic_locations_organization_id_locatio",
                        columns: x => new { x.organization_id, x.location_id },
                        principalTable: "clinic_locations",
                        principalColumns: new[] { "organization_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_schedule_overrides_doctors_organization_id_doctor_id",
                        columns: x => new { x.organization_id, x.doctor_id },
                        principalTable: "doctors",
                        principalColumns: new[] { "organization_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_schedule_overrides_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "appointment_sessions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    doctor_id = table.Column<Guid>(type: "uuid", nullable: false),
                    location_id = table.Column<Guid>(type: "uuid", nullable: false),
                    schedule_id = table.Column<Guid>(type: "uuid", nullable: true),
                    session_date = table.Column<DateOnly>(type: "date", nullable: false),
                    start_time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    end_time = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    capacity = table.Column<int>(type: "integer", nullable: false),
                    booked_count = table.Column<int>(type: "integer", nullable: false),
                    last_serial_no = table.Column<int>(type: "integer", nullable: false),
                    fee_new = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    fee_follow_up = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    fee_report = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_appointment_sessions", x => x.id);
                    table.UniqueConstraint("ak_appointment_sessions_organization_id_id", x => new { x.organization_id, x.id });
                    table.CheckConstraint("ck_sessions_booked", "booked_count >= 0 AND booked_count <= capacity");
                    table.CheckConstraint("ck_sessions_capacity", "capacity >= 0");
                    table.CheckConstraint("ck_sessions_serial", "last_serial_no >= booked_count");
                    table.CheckConstraint("ck_sessions_status", "status IN ('open', 'closed', 'cancelled')");
                    table.CheckConstraint("ck_sessions_time", "end_time > start_time");
                    table.ForeignKey(
                        name: "fk_appointment_sessions_clinic_locations_organization_id_locat",
                        columns: x => new { x.organization_id, x.location_id },
                        principalTable: "clinic_locations",
                        principalColumns: new[] { "organization_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_appointment_sessions_doctor_schedules_schedule_id",
                        column: x => x.schedule_id,
                        principalTable: "doctor_schedules",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "fk_appointment_sessions_doctors_organization_id_doctor_id",
                        columns: x => new { x.organization_id, x.doctor_id },
                        principalTable: "doctors",
                        principalColumns: new[] { "organization_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_appointment_sessions_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "appointments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    patient_name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    patient_phone = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    patient_age = table.Column<short>(type: "smallint", nullable: true),
                    visit_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    service_id = table.Column<Guid>(type: "uuid", nullable: true),
                    serial_no = table.Column<int>(type: "integer", nullable: false),
                    booking_code = table.Column<string>(type: "character varying(8)", maxLength: 8, nullable: false),
                    fee = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    source = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    created_by_member_id = table.Column<Guid>(type: "uuid", nullable: true),
                    cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_appointments", x => x.id);
                    table.UniqueConstraint("ak_appointments_organization_id_id", x => new { x.organization_id, x.id });
                    table.CheckConstraint("ck_appointments_age", "patient_age IS NULL OR patient_age BETWEEN 0 AND 130");
                    table.CheckConstraint("ck_appointments_phone", "patient_phone ~ '^\\+[0-9]{8,15}$'");
                    table.CheckConstraint("ck_appointments_serial", "serial_no > 0");
                    table.CheckConstraint("ck_appointments_source", "source IN ('ai', 'agent', 'walk_in')");
                    table.CheckConstraint("ck_appointments_status", "status IN ('booked', 'arrived', 'seen', 'no_show', 'cancelled')");
                    table.CheckConstraint("ck_appointments_visit_type", "visit_type IN ('new', 'follow_up', 'report')");
                    table.ForeignKey(
                        name: "fk_appointments_appointment_sessions_organization_id_session_id",
                        columns: x => new { x.organization_id, x.session_id },
                        principalTable: "appointment_sessions",
                        principalColumns: new[] { "organization_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_appointments_clinic_services_organization_id_service_id",
                        columns: x => new { x.organization_id, x.service_id },
                        principalTable: "clinic_services",
                        principalColumns: new[] { "organization_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_appointments_organization_members_organization_id_created_b",
                        columns: x => new { x.organization_id, x.created_by_member_id },
                        principalTable: "organization_members",
                        principalColumns: new[] { "organization_id", "id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_appointments_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_appointment_sessions_doctor_id_location_id_session_date_sta",
                table: "appointment_sessions",
                columns: new[] { "doctor_id", "location_id", "session_date", "start_time" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_appointment_sessions_organization_id_doctor_id",
                table: "appointment_sessions",
                columns: new[] { "organization_id", "doctor_id" });

            migrationBuilder.CreateIndex(
                name: "ix_appointment_sessions_organization_id_location_id",
                table: "appointment_sessions",
                columns: new[] { "organization_id", "location_id" });

            migrationBuilder.CreateIndex(
                name: "ix_appointment_sessions_organization_id_session_date_doctor_id",
                table: "appointment_sessions",
                columns: new[] { "organization_id", "session_date", "doctor_id" });

            migrationBuilder.CreateIndex(
                name: "ix_appointment_sessions_schedule_id_session_date",
                table: "appointment_sessions",
                columns: new[] { "schedule_id", "session_date" });

            migrationBuilder.CreateIndex(
                name: "ix_appointments_organization_id_booking_code",
                table: "appointments",
                columns: new[] { "organization_id", "booking_code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_appointments_organization_id_created_by_member_id",
                table: "appointments",
                columns: new[] { "organization_id", "created_by_member_id" });

            migrationBuilder.CreateIndex(
                name: "ix_appointments_organization_id_service_id",
                table: "appointments",
                columns: new[] { "organization_id", "service_id" });

            migrationBuilder.CreateIndex(
                name: "ix_appointments_organization_id_session_id_status",
                table: "appointments",
                columns: new[] { "organization_id", "session_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_appointments_session_id_serial_no",
                table: "appointments",
                columns: new[] { "session_id", "serial_no" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_clinic_locations_organization_id_name",
                table: "clinic_locations",
                columns: new[] { "organization_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_clinic_services_name",
                table: "clinic_services",
                column: "name")
                .Annotation("Npgsql:IndexMethod", "gin")
                .Annotation("Npgsql:IndexOperators", new[] { "gin_trgm_ops" });

            migrationBuilder.CreateIndex(
                name: "ix_clinic_services_organization_id_is_active",
                table: "clinic_services",
                columns: new[] { "organization_id", "is_active" });

            migrationBuilder.CreateIndex(
                name: "ix_doctor_schedules_organization_id_doctor_id_weekday",
                table: "doctor_schedules",
                columns: new[] { "organization_id", "doctor_id", "weekday" });

            migrationBuilder.CreateIndex(
                name: "ix_doctor_schedules_organization_id_location_id",
                table: "doctor_schedules",
                columns: new[] { "organization_id", "location_id" });

            migrationBuilder.CreateIndex(
                name: "ix_doctors_organization_id_is_active",
                table: "doctors",
                columns: new[] { "organization_id", "is_active" });

            migrationBuilder.CreateIndex(
                name: "ix_schedule_overrides_organization_id_doctor_id_override_date",
                table: "schedule_overrides",
                columns: new[] { "organization_id", "doctor_id", "override_date" });

            migrationBuilder.CreateIndex(
                name: "ix_schedule_overrides_organization_id_location_id",
                table: "schedule_overrides",
                columns: new[] { "organization_id", "location_id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "appointments");

            migrationBuilder.DropTable(
                name: "schedule_overrides");

            migrationBuilder.DropTable(
                name: "appointment_sessions");

            migrationBuilder.DropTable(
                name: "clinic_services");

            migrationBuilder.DropTable(
                name: "doctor_schedules");

            migrationBuilder.DropTable(
                name: "clinic_locations");

            migrationBuilder.DropTable(
                name: "doctors");
        }
    }
}
