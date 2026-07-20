using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class StorePaymentFlowSources : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "SourceKey",
                table: "Refunds",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.Sql(
                """UPDATE "Refunds" SET "SourceKey" = 'legacy:' || "Id"::text""");

            migrationBuilder.AlterColumn<string>(
                name: "SourceKey",
                table: "Refunds",
                type: "character varying(128)",
                maxLength: 128,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(128)",
                oldMaxLength: 128,
                oldNullable: true);

            migrationBuilder.AddColumn<long>(
                name: "RequestedDriverId",
                table: "Bookings",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Refunds_SourceKey",
                table: "Refunds",
                column: "SourceKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Bookings_RequestedDriverId",
                table: "Bookings",
                column: "RequestedDriverId");

            migrationBuilder.AddForeignKey(
                name: "FK_Bookings_Drivers_RequestedDriverId",
                table: "Bookings",
                column: "RequestedDriverId",
                principalTable: "Drivers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Bookings_Drivers_RequestedDriverId",
                table: "Bookings");

            migrationBuilder.DropIndex(
                name: "IX_Refunds_SourceKey",
                table: "Refunds");

            migrationBuilder.DropIndex(
                name: "IX_Bookings_RequestedDriverId",
                table: "Bookings");

            migrationBuilder.DropColumn(
                name: "SourceKey",
                table: "Refunds");

            migrationBuilder.DropColumn(
                name: "RequestedDriverId",
                table: "Bookings");
        }
    }
}
