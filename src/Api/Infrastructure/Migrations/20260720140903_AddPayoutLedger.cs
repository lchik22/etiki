using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddPayoutLedger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Payouts",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    DriverId = table.Column<long>(type: "bigint", nullable: false),
                    PeriodFrom = table.Column<DateOnly>(type: "date", nullable: false),
                    PeriodTo = table.Column<DateOnly>(type: "date", nullable: false),
                    TotalTetri = table.Column<int>(type: "integer", nullable: false),
                    BankReference = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    PaidAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Payouts", x => x.Id);
                    table.CheckConstraint("CK_Payouts_SettlementReference", "(\"PaidAtUtc\" IS NULL AND \"BankReference\" IS NULL) OR (\"PaidAtUtc\" IS NOT NULL AND length(btrim(\"BankReference\")) > 0)");
                    table.CheckConstraint("CK_Payouts_SevenDayPeriod", "EXTRACT(ISODOW FROM \"PeriodFrom\") = 1 AND \"PeriodTo\" = \"PeriodFrom\" + 6");
                    table.ForeignKey(
                        name: "FK_Payouts_Drivers_DriverId",
                        column: x => x.DriverId,
                        principalTable: "Drivers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PayoutItems",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    PayoutId = table.Column<long>(type: "bigint", nullable: false),
                    BookingId = table.Column<long>(type: "bigint", nullable: false),
                    GrossTetri = table.Column<int>(type: "integer", nullable: false),
                    CommissionTetri = table.Column<int>(type: "integer", nullable: false),
                    NetTetri = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PayoutItems", x => x.Id);
                    table.CheckConstraint("CK_PayoutItems_ValidAmounts", "\"GrossTetri\" > 0 AND \"CommissionTetri\" >= 0 AND \"CommissionTetri\" <= \"GrossTetri\" AND (\"NetTetri\" = \"GrossTetri\" - \"CommissionTetri\" OR \"NetTetri\" = -\"CommissionTetri\")");
                    table.ForeignKey(
                        name: "FK_PayoutItems_Bookings_BookingId",
                        column: x => x.BookingId,
                        principalTable: "Bookings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PayoutItems_Payouts_PayoutId",
                        column: x => x.PayoutId,
                        principalTable: "Payouts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PayoutItems_BookingId",
                table: "PayoutItems",
                column: "BookingId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PayoutItems_PayoutId",
                table: "PayoutItems",
                column: "PayoutId");

            migrationBuilder.CreateIndex(
                name: "IX_Payouts_Driver_Period",
                table: "Payouts",
                columns: new[] { "DriverId", "PeriodFrom", "PeriodTo" },
                unique: true);

            migrationBuilder.Sql(
                """
                CREATE FUNCTION "GuardPayoutMutation"()
                RETURNS trigger AS $$
                BEGIN
                    IF TG_OP = 'INSERT' THEN
                        NEW."TotalTetri" := 0;
                        RETURN NEW;
                    END IF;

                    IF OLD."PaidAtUtc" IS NOT NULL AND NEW IS DISTINCT FROM OLD THEN
                        RAISE EXCEPTION 'A settled payout is immutable.';
                    END IF;
                    IF NEW."DriverId" <> OLD."DriverId"
                        OR NEW."PeriodFrom" <> OLD."PeriodFrom"
                        OR NEW."PeriodTo" <> OLD."PeriodTo"
                        OR NEW."CreatedAtUtc" <> OLD."CreatedAtUtc" THEN
                        RAISE EXCEPTION 'A payout identity and period are immutable.';
                    END IF;

                    NEW."TotalTetri" := COALESCE((
                        SELECT SUM(item."NetTetri")
                        FROM "PayoutItems" AS item
                        WHERE item."PayoutId" = NEW."Id"
                    ), 0);
                    RETURN NEW;
                END;
                $$ LANGUAGE plpgsql;

                CREATE TRIGGER "TR_Payouts_GuardMutation"
                BEFORE INSERT OR UPDATE ON "Payouts"
                FOR EACH ROW EXECUTE FUNCTION "GuardPayoutMutation"();

                CREATE FUNCTION "GuardPayoutItemMutation"()
                RETURNS trigger AS $$
                BEGIN
                    IF TG_OP <> 'INSERT' THEN
                        RAISE EXCEPTION 'Payout items are immutable.';
                    END IF;
                    IF EXISTS (
                        SELECT 1 FROM "Payouts"
                        WHERE "Id" = NEW."PayoutId" AND "PaidAtUtc" IS NOT NULL
                    ) THEN
                        RAISE EXCEPTION 'A settled payout cannot accept new items.';
                    END IF;
                    RETURN NEW;
                END;
                $$ LANGUAGE plpgsql;

                CREATE TRIGGER "TR_PayoutItems_GuardMutation"
                BEFORE INSERT OR UPDATE OR DELETE ON "PayoutItems"
                FOR EACH ROW EXECUTE FUNCTION "GuardPayoutItemMutation"();

                CREATE FUNCTION "RefreshPayoutTotal"()
                RETURNS trigger AS $$
                BEGIN
                    UPDATE "Payouts"
                    SET "TotalTetri" = COALESCE((
                            SELECT SUM(item."NetTetri")
                            FROM "PayoutItems" AS item
                            WHERE item."PayoutId" = NEW."PayoutId"
                        ), 0),
                        "UpdatedAtUtc" = CURRENT_TIMESTAMP
                    WHERE "Id" = NEW."PayoutId";
                    RETURN NULL;
                END;
                $$ LANGUAGE plpgsql;

                CREATE TRIGGER "TR_PayoutItems_RefreshTotal"
                AFTER INSERT ON "PayoutItems"
                FOR EACH ROW EXECUTE FUNCTION "RefreshPayoutTotal"();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP TRIGGER "TR_PayoutItems_RefreshTotal" ON "PayoutItems";
                DROP FUNCTION "RefreshPayoutTotal"();
                DROP TRIGGER "TR_PayoutItems_GuardMutation" ON "PayoutItems";
                DROP FUNCTION "GuardPayoutItemMutation"();
                DROP TRIGGER "TR_Payouts_GuardMutation" ON "Payouts";
                DROP FUNCTION "GuardPayoutMutation"();
                """);

            migrationBuilder.DropTable(
                name: "PayoutItems");

            migrationBuilder.DropTable(
                name: "Payouts");
        }
    }
}
