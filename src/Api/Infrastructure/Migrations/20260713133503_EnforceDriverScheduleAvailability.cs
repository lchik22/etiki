using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class EnforceDriverScheduleAvailability : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                CREATE FUNCTION enforce_availability_block_without_confirmed_trip()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $function$
                BEGIN
                    PERFORM 1
                    FROM "Drivers"
                    WHERE "Id" = NEW."DriverId"
                    FOR UPDATE;

                    IF EXISTS (
                        SELECT 1
                        FROM "Bookings"
                        WHERE "DriverId" = NEW."DriverId"
                          AND "TravelDate" = NEW."Date"
                          AND "Status" = 'Confirmed'
                    ) THEN
                        RAISE EXCEPTION USING
                            ERRCODE = '23514',
                            MESSAGE = 'A confirmed trip already occupies this driver date.',
                            CONSTRAINT = 'CK_DriverSchedule_NoConfirmedTripConflict';
                    END IF;

                    RETURN NEW;
                END;
                $function$;

                CREATE TRIGGER "TR_DriverAvailabilityBlocks_NoConfirmedBooking"
                BEFORE INSERT OR UPDATE OF "DriverId", "Date"
                ON "DriverAvailabilityBlocks"
                FOR EACH ROW
                EXECUTE FUNCTION enforce_availability_block_without_confirmed_trip();
                """);

            migrationBuilder.Sql(
                """
                CREATE FUNCTION enforce_confirmed_trip_without_availability_block()
                RETURNS trigger
                LANGUAGE plpgsql
                AS $function$
                BEGIN
                    IF NEW."Status" <> 'Confirmed' THEN
                        RETURN NEW;
                    END IF;

                    PERFORM 1
                    FROM "Drivers"
                    WHERE "Id" = NEW."DriverId"
                    FOR UPDATE;

                    IF EXISTS (
                        SELECT 1
                        FROM "DriverAvailabilityBlocks"
                        WHERE "DriverId" = NEW."DriverId"
                          AND "Date" = NEW."TravelDate"
                    ) THEN
                        RAISE EXCEPTION USING
                            ERRCODE = '23514',
                            MESSAGE = 'An availability block already occupies this driver date.',
                            CONSTRAINT = 'CK_DriverSchedule_NoConfirmedTripConflict';
                    END IF;

                    RETURN NEW;
                END;
                $function$;

                CREATE TRIGGER "TR_Bookings_NoBlockedConfirmedDate"
                BEFORE INSERT OR UPDATE OF "Status", "DriverId", "TravelDate"
                ON "Bookings"
                FOR EACH ROW
                EXECUTE FUNCTION enforce_confirmed_trip_without_availability_block();
                """);

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP TRIGGER "TR_Bookings_NoBlockedConfirmedDate" ON "Bookings";
                DROP FUNCTION enforce_confirmed_trip_without_availability_block();
                DROP TRIGGER "TR_DriverAvailabilityBlocks_NoConfirmedBooking" ON "DriverAvailabilityBlocks";
                DROP FUNCTION enforce_availability_block_without_confirmed_trip();
                """);

        }
    }
}
