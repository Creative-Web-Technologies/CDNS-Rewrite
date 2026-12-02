using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Cdns.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ContainerStatusUniquePerContainer : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_cus_dec_container_statuses_external_system_number_container",
                table: "cus_dec_container_statuses");

            migrationBuilder.CreateIndex(
                name: "ix_cus_dec_container_statuses_external_system_number_container",
                table: "cus_dec_container_statuses",
                columns: new[] { "external_system_number", "container_status_number", "container_number" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_cus_dec_container_statuses_external_system_number_container",
                table: "cus_dec_container_statuses");

            migrationBuilder.CreateIndex(
                name: "ix_cus_dec_container_statuses_external_system_number_container",
                table: "cus_dec_container_statuses",
                columns: new[] { "external_system_number", "container_status_number" },
                unique: true);
        }
    }
}
