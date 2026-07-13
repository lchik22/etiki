using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class EnforceActiveDriverPhoto : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                UPDATE "Drivers"
                SET "Status" = 'Suspended', "UpdatedAtUtc" = CURRENT_TIMESTAMP
                WHERE "Status" = 'Active'
                  AND ("Photo" IS NULL OR "Photo" ~ '^[[:space:]]*$');
                """);

            migrationBuilder.AddCheckConstraint(
                name: "CK_Drivers_ActiveRequiresPhoto",
                table: "Drivers",
                sql: "\"Status\" <> 'Active' OR (\"Photo\" IS NOT NULL AND \"Photo\" !~ '^[[:space:]]*$')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Drivers_ActiveRequiresPhoto",
                table: "Drivers");
        }
    }
}
