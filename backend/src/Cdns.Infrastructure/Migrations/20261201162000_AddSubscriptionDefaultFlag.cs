using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Cdns.Infrastructure.Persistence;

#nullable disable

namespace Cdns.Infrastructure.Migrations
{
    /// <inheritdoc />
    [DbContext(typeof(CdnsDbContext))]
    [Migration("20261201162000_AddSubscriptionDefaultFlag")]
    public partial class AddSubscriptionDefaultFlag : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_default",
                table: "subscriptions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "ix_subscriptions_is_default",
                table: "subscriptions",
                column: "is_default",
                unique: true,
                filter: "\"is_default\" = true AND \"is_deleted\" = false");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_subscriptions_is_default",
                table: "subscriptions");

            migrationBuilder.DropColumn(
                name: "is_default",
                table: "subscriptions");
        }
    }
}
