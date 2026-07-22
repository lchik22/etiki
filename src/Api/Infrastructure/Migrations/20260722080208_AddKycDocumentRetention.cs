using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddKycDocumentRetention : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "OffboardedAtUtc",
                table: "Drivers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "StorageDeletionTombstones",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Bucket = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ObjectKey = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Reason = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    OffsiteDeletedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StorageDeletionTombstones", x => x.Id);
                    table.CheckConstraint("CK_StorageDeletionTombstones_SafeTarget", "\"Bucket\" = 'docs' AND \"ObjectKey\" ~ '^[A-Za-z0-9][A-Za-z0-9._/-]*$' AND position('..' in \"ObjectKey\") = 0");
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_Drivers_OffboardedTimestamp",
                table: "Drivers",
                sql: "(\"Status\" = 'Offboarded' AND \"OffboardedAtUtc\" IS NOT NULL) OR (\"Status\" <> 'Offboarded' AND \"OffboardedAtUtc\" IS NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_StorageDeletionTombstones_Bucket_ObjectKey",
                table: "StorageDeletionTombstones",
                columns: new[] { "Bucket", "ObjectKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_StorageDeletionTombstones_OffsiteDeletedAtUtc_Id",
                table: "StorageDeletionTombstones",
                columns: new[] { "OffsiteDeletedAtUtc", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "StorageDeletionTombstones");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Drivers_OffboardedTimestamp",
                table: "Drivers");

            migrationBuilder.DropColumn(
                name: "OffboardedAtUtc",
                table: "Drivers");
        }
    }
}
