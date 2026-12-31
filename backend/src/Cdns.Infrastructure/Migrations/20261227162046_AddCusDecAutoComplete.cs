using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cdns.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCusDecAutoComplete : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "auto_complete_enabled_at",
                table: "members",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "consignee_auto_complete_blocked",
                table: "cus_decs",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "declarant_auto_complete_blocked",
                table: "cus_decs",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "auto_complete_enabled_at",
                table: "members");

            migrationBuilder.DropColumn(
                name: "consignee_auto_complete_blocked",
                table: "cus_decs");

            migrationBuilder.DropColumn(
                name: "declarant_auto_complete_blocked",
                table: "cus_decs");
        }
    }
}
