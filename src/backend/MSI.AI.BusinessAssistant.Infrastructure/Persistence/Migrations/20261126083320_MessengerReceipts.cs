using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MSI.AI.BusinessAssistant.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MessengerReceipts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "customer_delivered_up_to",
                table: "conversations",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "customer_read_up_to",
                table: "conversations",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "customer_delivered_up_to",
                table: "conversations");

            migrationBuilder.DropColumn(
                name: "customer_read_up_to",
                table: "conversations");
        }
    }
}
