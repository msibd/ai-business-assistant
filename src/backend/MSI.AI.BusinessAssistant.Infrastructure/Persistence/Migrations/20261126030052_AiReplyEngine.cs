using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MSI.AI.BusinessAssistant.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AiReplyEngine : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "handoff_reason",
                table: "conversations",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "conversation_id",
                table: "appointments",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "customer_identity_id",
                table: "appointments",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_appointments_customer_identity",
                table: "appointments",
                columns: new[] { "organization_id", "customer_identity_id" },
                filter: "customer_identity_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ix_appointments_organization_id_conversation_id",
                table: "appointments",
                columns: new[] { "organization_id", "conversation_id" });

            migrationBuilder.AddForeignKey(
                name: "fk_appointments_conversations_organization_id_conversation_id",
                table: "appointments",
                columns: new[] { "organization_id", "conversation_id" },
                principalTable: "conversations",
                principalColumns: new[] { "organization_id", "id" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_appointments_customer_channel_identities_organization_id_cu",
                table: "appointments",
                columns: new[] { "organization_id", "customer_identity_id" },
                principalTable: "customer_channel_identities",
                principalColumns: new[] { "organization_id", "id" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_appointments_conversations_organization_id_conversation_id",
                table: "appointments");

            migrationBuilder.DropForeignKey(
                name: "fk_appointments_customer_channel_identities_organization_id_cu",
                table: "appointments");

            migrationBuilder.DropIndex(
                name: "ix_appointments_customer_identity",
                table: "appointments");

            migrationBuilder.DropIndex(
                name: "ix_appointments_organization_id_conversation_id",
                table: "appointments");

            migrationBuilder.DropColumn(
                name: "handoff_reason",
                table: "conversations");

            migrationBuilder.DropColumn(
                name: "conversation_id",
                table: "appointments");

            migrationBuilder.DropColumn(
                name: "customer_identity_id",
                table: "appointments");
        }
    }
}
