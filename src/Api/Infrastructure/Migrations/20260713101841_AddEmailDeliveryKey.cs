using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddEmailDeliveryKey : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DeliveryKey",
                table: "EmailLogs",
                type: "character varying(36)",
                maxLength: 36,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_EmailLogs_DeliveryKey_Sent",
                table: "EmailLogs",
                column: "DeliveryKey",
                unique: true,
                filter: "\"DeliveryKey\" IS NOT NULL AND \"Status\" = 'Sent'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_EmailLogs_DeliveryKey_Sent",
                table: "EmailLogs");

            migrationBuilder.DropColumn(
                name: "DeliveryKey",
                table: "EmailLogs");
        }
    }
}
