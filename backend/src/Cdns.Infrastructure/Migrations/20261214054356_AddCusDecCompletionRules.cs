using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace Cdns.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddCusDecCompletionRules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "cus_dec_completion_rules",
                columns: table => new
                {
                    completion_rule_id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    status_value = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    office_code = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: ""),
                    counts_as_exit = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cus_dec_completion_rules", x => x.completion_rule_id);
                });

            migrationBuilder.InsertData(
                table: "cus_dec_completion_rules",
                columns: new[] { "completion_rule_id", "counts_as_exit", "office_code", "status_value" },
                values: new object[,]
                {
                    { -4, false, "", "Cancelled" },
                    { -3, false, "", "900" },
                    { -2, true, "", "Totally exited" },
                    { -1, true, "", "700" }
                });

            migrationBuilder.CreateIndex(
                name: "ix_cus_dec_completion_rules_status_value_office_code",
                table: "cus_dec_completion_rules",
                columns: new[] { "status_value", "office_code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "cus_dec_completion_rules");
        }
    }
}
