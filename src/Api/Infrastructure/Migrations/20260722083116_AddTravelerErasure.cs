using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddTravelerErasure : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "PersonalDataErasedAtUtc",
                table: "Bookings",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "TravelerErasures",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ExecutedByUserId = table.Column<long>(type: "bigint", nullable: false),
                    AccountCount = table.Column<int>(type: "integer", nullable: false),
                    BookingCount = table.Column<int>(type: "integer", nullable: false),
                    ReviewCount = table.Column<int>(type: "integer", nullable: false),
                    CustomTripRequestCount = table.Column<int>(type: "integer", nullable: false),
                    ConsentRecordCount = table.Column<int>(type: "integer", nullable: false),
                    EmailLogCount = table.Column<int>(type: "integer", nullable: false),
                    AtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TravelerErasures", x => x.Id);
                    table.CheckConstraint("CK_TravelerErasures_NonNegativeCounts", "\"AccountCount\" >= 0 AND \"BookingCount\" >= 0 AND \"ReviewCount\" >= 0 AND \"CustomTripRequestCount\" >= 0 AND \"ConsentRecordCount\" >= 0 AND \"EmailLogCount\" >= 0");
                    table.ForeignKey(
                        name: "FK_TravelerErasures_AspNetUsers_ExecutedByUserId",
                        column: x => x.ExecutedByUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TravelerErasures_AtUtc",
                table: "TravelerErasures",
                column: "AtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_TravelerErasures_ExecutedByUserId",
                table: "TravelerErasures",
                column: "ExecutedByUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TravelerErasures");

            migrationBuilder.DropColumn(
                name: "PersonalDataErasedAtUtc",
                table: "Bookings");
        }
    }
}
