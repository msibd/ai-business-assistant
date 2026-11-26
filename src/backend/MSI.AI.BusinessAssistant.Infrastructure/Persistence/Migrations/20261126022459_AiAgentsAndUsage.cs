using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MSI.AI.BusinessAssistant.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AiAgentsAndUsage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ai_run_id",
                table: "messages",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ai_agents",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    tone = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    language_mode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    custom_instructions = table.Column<string>(type: "text", nullable: true),
                    greeting_message = table.Column<string>(type: "text", nullable: true),
                    clinic_info = table.Column<string>(type: "text", nullable: true),
                    handoff_keywords = table.Column<List<string>>(type: "text[]", nullable: false),
                    outside_hours_behavior = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    model_tier = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    booking_mode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    business_hours = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ai_agents", x => x.id);
                    table.UniqueConstraint("ak_ai_agents_organization_id_id", x => new { x.organization_id, x.id });
                    table.CheckConstraint("ck_ai_agents_booking_mode", "booking_mode IN ('instant', 'request')");
                    table.CheckConstraint("ck_ai_agents_clinic_info_len", "char_length(clinic_info) <= 4000");
                    table.CheckConstraint("ck_ai_agents_greeting_len", "char_length(greeting_message) <= 500");
                    table.CheckConstraint("ck_ai_agents_instructions_len", "char_length(custom_instructions) <= 2000");
                    table.CheckConstraint("ck_ai_agents_language_mode", "language_mode IN ('auto', 'bn', 'en')");
                    table.CheckConstraint("ck_ai_agents_model_tier", "model_tier IN ('standard', 'advanced')");
                    table.CheckConstraint("ck_ai_agents_outside_hours", "outside_hours_behavior IN ('reply_normally', 'reply_and_inform_closed', 'handoff_only')");
                    table.CheckConstraint("ck_ai_agents_tone", "tone IN ('friendly', 'formal')");
                    table.ForeignKey(
                        name: "fk_ai_agents_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ai_runs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    conversation_id = table.Column<Guid>(type: "uuid", nullable: true),
                    trigger_message_id = table.Column<Guid>(type: "uuid", nullable: true),
                    is_test = table.Column<bool>(type: "boolean", nullable: false),
                    provider = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    model = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    input_tokens = table.Column<int>(type: "integer", nullable: false),
                    cached_input_tokens = table.Column<int>(type: "integer", nullable: false),
                    output_tokens = table.Column<int>(type: "integer", nullable: false),
                    estimated_cost_usd = table.Column<decimal>(type: "numeric(12,6)", precision: 12, scale: 6, nullable: false),
                    latency_ms = table.Column<int>(type: "integer", nullable: false),
                    tool_call_count = table.Column<int>(type: "integer", nullable: false),
                    outcome = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    error_code = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ai_runs", x => x.id);
                    table.UniqueConstraint("ak_ai_runs_organization_id_id", x => new { x.organization_id, x.id });
                    table.CheckConstraint("ck_ai_runs_numbers", "input_tokens >= 0 AND cached_input_tokens >= 0 AND output_tokens >= 0 AND estimated_cost_usd >= 0 AND latency_ms >= 0 AND tool_call_count >= 0");
                    table.CheckConstraint("ck_ai_runs_outcome", "outcome IN ('replied', 'handed_off', 'blocked_by_check', 'failed', 'skipped')");
                    table.ForeignKey(
                        name: "fk_ai_runs_conversations_organization_id_conversation_id",
                        columns: x => new { x.organization_id, x.conversation_id },
                        principalTable: "conversations",
                        principalColumns: new[] { "organization_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_ai_runs_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ai_usage_monthly",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: false),
                    month = table.Column<DateOnly>(type: "date", nullable: false),
                    replies = table.Column<int>(type: "integer", nullable: false),
                    test_messages = table.Column<int>(type: "integer", nullable: false),
                    cost_usd = table.Column<decimal>(type: "numeric(14,6)", precision: 14, scale: 6, nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_ai_usage_monthly", x => x.id);
                    table.UniqueConstraint("ak_ai_usage_monthly_organization_id_id", x => new { x.organization_id, x.id });
                    table.CheckConstraint("ck_ai_usage_monthly_numbers", "replies >= 0 AND test_messages >= 0 AND cost_usd >= 0 AND extract(day from month) = 1");
                    table.ForeignKey(
                        name: "fk_ai_usage_monthly_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_messages_ai_run_id",
                table: "messages",
                column: "ai_run_id");

            migrationBuilder.CreateIndex(
                name: "ux_ai_agents_organization",
                table: "ai_agents",
                column: "organization_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_ai_runs_org_created",
                table: "ai_runs",
                columns: new[] { "organization_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_ai_runs_organization_id_conversation_id",
                table: "ai_runs",
                columns: new[] { "organization_id", "conversation_id" });

            migrationBuilder.CreateIndex(
                name: "ux_ai_usage_monthly_org_month",
                table: "ai_usage_monthly",
                columns: new[] { "organization_id", "month" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_messages_ai_runs_ai_run_id",
                table: "messages",
                column: "ai_run_id",
                principalTable: "ai_runs",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_messages_ai_runs_ai_run_id",
                table: "messages");

            migrationBuilder.DropTable(
                name: "ai_agents");

            migrationBuilder.DropTable(
                name: "ai_runs");

            migrationBuilder.DropTable(
                name: "ai_usage_monthly");

            migrationBuilder.DropIndex(
                name: "ix_messages_ai_run_id",
                table: "messages");

            migrationBuilder.DropColumn(
                name: "ai_run_id",
                table: "messages");
        }
    }
}
