using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class EnforceSequentialRefunds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Refunds_OneInitiatedPerPayment",
                table: "Refunds",
                column: "PaymentId",
                unique: true,
                filter: "\"Status\" = 'Initiated'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Refunds_OneInitiatedPerPayment",
                table: "Refunds");
        }
    }
}
