using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MSI.AI.BusinessAssistant.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OrganizationVerification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "verification_status",
                table: "organizations",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "unverified");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "verified_at",
                table: "organizations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_organizations_verification_status",
                table: "organizations",
                sql: "verification_status IN ('unverified', 'submitted', 'verified', 'rejected')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_organizations_verification_status",
                table: "organizations");

            migrationBuilder.DropColumn(
                name: "verification_status",
                table: "organizations");

            migrationBuilder.DropColumn(
                name: "verified_at",
                table: "organizations");
        }
    }
}
