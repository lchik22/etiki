using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Auditing;
using Api.Modules.Identity;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Booking;

public sealed record DriverTripSummaryResponse(
    long Id,
    string PublicCode,
    string Status,
    string RouteTitle,
    DateOnly TravelDate,
    TimeOnly PickupTime,
    DateTime PickupAtUtc,
    string PickupText,
    string? DropoffText,
    string VehicleClass,
    int Pax);

public sealed record DriverTripListResponse(
    int Total,
    int Page,
    int PageSize,
    IReadOnlyList<DriverTripSummaryResponse> Items);

public sealed record DriverTripAddOnResponse(string Name, int PriceTetri);

public sealed record DriverTripDetailResponse(
    long Id,
    string PublicCode,
    string Status,
    string RouteTitle,
    DateOnly TravelDate,
    TimeOnly PickupTime,
    DateTime PickupAtUtc,
    string PickupText,
    string? DropoffText,
    string VehicleClass,
    int Pax,
    string? FlightNumber,
    string? Notes,
    string ContactName,
    string ContactEmail,
    string ContactPhone,
    IReadOnlyList<DriverTripAddOnResponse> AddOns,
    string PaymentMethod,
    string CollectedBy,
    int TotalTetri);

public sealed record DriverConfirmedDateResponse(
    long BookingId,
    string PublicCode,
    DateOnly Date);

public sealed record DriverAvailabilityResponse(
    DateOnly From,
    DateOnly To,
    IReadOnlyList<DateOnly> BlockedDates,
    IReadOnlyList<DriverConfirmedDateResponse> ConfirmedTrips);

public sealed record DriverProfileResponse(
    string DisplayName,
    string? BioEn,
    string[] Languages,
    string? Photo,
    string Status,
    string? Email,
    string? Phone);

public sealed record DriverEarningResponse(
    long BookingId,
    string PublicCode,
    string RouteTitle,
    DateOnly TravelDate,
    string Status,
    string CollectedBy,
    decimal CommissionPct,
    int GrossTetri,
    int CommissionTetri,
    int NetTetri,
    string PayoutStatus,
    long? PayoutId,
    DateOnly? PayoutPeriodFrom,
    DateOnly? PayoutPeriodTo,
    DateTime? PayoutPaidAtUtc);

public sealed record DriverEarningsResponse(
    int Total,
    int Page,
    int PageSize,
    int TotalGrossTetri,
    int TotalCommissionTetri,
    int TotalNetTetri,
    int UnassignedNetTetri,
    int PendingNetTetri,
    int PaidNetTetri,
    IReadOnlyList<DriverEarningResponse> Items);

public static class DriverConsoleDatabase
{
    public const string AvailabilityConflictConstraint = "CK_DriverSchedule_NoConfirmedTripConflict";
}

public static class DriverConsoleEndpoints
{
    private const int MaxPageSize = 100;
    private const int MaxAvailabilityRangeDays = 366;

    public static IEndpointRouteBuilder MapDriverConsoleEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1/driver")
            .RequireAuthorization(AuthPolicies.Driver);

        group.MapGet("/trips", ListTrips);
        group.MapGet("/trips/{id:long}", GetTrip);
        group.MapGet("/availability", GetAvailability);
        group.MapPut("/availability/{date}", BlockDate);
        group.MapDelete("/availability/{date}", UnblockDate);
        group.MapGet("/profile", GetProfile);
        group.MapPut("/profile", UpdateProfile)
            .WithValidation<UpdateDriverProfileRequest>();
        group.MapGet("/earnings", GetEarnings);

        return app;
    }

    private static async Task<IResult> ListTrips(
        HttpResponse response,
        ICurrentActor actor,
        AppDbContext db,
        CancellationToken cancellationToken,
        string scope = "upcoming",
        int page = 1,
        int pageSize = 20)
    {
        NoStore(response);
        if (!TryValidatePage(page, pageSize, out var problem))
        {
            return problem!;
        }

        if (scope is not ("upcoming" or "history"))
        {
            return TypedResults.Problem(
                title: "Unknown trip scope.",
                detail: "Use 'upcoming' or 'history'.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var driverId = await ResolveDriverIdAsync(actor, db, cancellationToken);
        if (driverId is null)
        {
            return TypedResults.NotFound();
        }

        var query = db.Bookings
            .AsNoTracking()
            .Where(booking => booking.DriverId == driverId);
        query = scope == "upcoming"
            ? query.Where(booking => booking.Status == BookingStatus.Confirmed)
            : query.Where(booking => booking.Status != BookingStatus.Confirmed);

        var total = await query.CountAsync(cancellationToken);
        var ordered = scope == "upcoming"
            ? query.OrderBy(booking => booking.PickupAtUtc).ThenBy(booking => booking.Id)
            : query.OrderByDescending(booking => booking.PickupAtUtc).ThenByDescending(booking => booking.Id);
        var rows = await ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(booking => new
            {
                booking.Id,
                booking.PublicCode,
                booking.Status,
                RouteTitle = booking.RouteProduct.TitleEn,
                booking.TravelDate,
                booking.PickupTime,
                booking.PickupAtUtc,
                booking.PickupText,
                booking.DropoffText,
                VehicleClass = booking.VehicleClass.NameEn,
                booking.Pax,
            })
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(new DriverTripListResponse(
            total,
            page,
            pageSize,
            rows.Select(row => new DriverTripSummaryResponse(
                row.Id,
                row.PublicCode,
                StatusValue(row.Status),
                row.RouteTitle,
                row.TravelDate,
                row.PickupTime,
                row.PickupAtUtc,
                row.PickupText,
                row.DropoffText,
                row.VehicleClass,
                row.Pax))
                .ToList()));
    }

    private static async Task<IResult> GetTrip(
        long id,
        HttpResponse response,
        ICurrentActor actor,
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        NoStore(response);
        var driverId = await ResolveDriverIdAsync(actor, db, cancellationToken);
        if (driverId is null)
        {
            return TypedResults.NotFound();
        }

        var booking = await db.Bookings
            .AsNoTracking()
            .AsSplitQuery()
            .Include(row => row.RouteProduct)
            .Include(row => row.VehicleClass)
            .Include(row => row.AddOns).ThenInclude(item => item.AddOn)
            .SingleOrDefaultAsync(
                row => row.Id == id && row.DriverId == driverId,
                cancellationToken);
        if (booking is null)
        {
            return TypedResults.NotFound();
        }

        return TypedResults.Ok(new DriverTripDetailResponse(
            booking.Id,
            booking.PublicCode,
            StatusValue(booking.Status),
            booking.RouteProduct.TitleEn,
            booking.TravelDate,
            booking.PickupTime,
            booking.PickupAtUtc,
            booking.PickupText,
            booking.DropoffText,
            booking.VehicleClass.NameEn,
            booking.Pax,
            booking.FlightNumber,
            booking.Notes,
            booking.ContactName,
            booking.ContactEmail,
            booking.ContactPhone,
            booking.AddOns
                .OrderBy(item => item.Id)
                .Select(item => new DriverTripAddOnResponse(item.AddOn.NameEn, item.PriceTetri))
                .ToList(),
            PaymentMethodValue(booking.PaymentMethod),
            CollectedByValue(booking.CollectedBy),
            booking.TotalTetri));
    }

    private static async Task<IResult> GetAvailability(
        DateOnly from,
        DateOnly to,
        HttpResponse response,
        ICurrentActor actor,
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        NoStore(response);
        var dayCount = to.DayNumber - from.DayNumber + 1;
        if (dayCount is < 1 or > MaxAvailabilityRangeDays)
        {
            return TypedResults.Problem(
                title: "Invalid availability range.",
                detail: $"The range must contain between 1 and {MaxAvailabilityRangeDays} days.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        var driverId = await ResolveDriverIdAsync(actor, db, cancellationToken);
        if (driverId is null)
        {
            return TypedResults.NotFound();
        }

        var blockedDates = await db.DriverAvailabilityBlocks
            .AsNoTracking()
            .Where(block => block.DriverId == driverId && block.Date >= from && block.Date <= to)
            .OrderBy(block => block.Date)
            .Select(block => block.Date)
            .ToListAsync(cancellationToken);
        var confirmedTrips = await db.Bookings
            .AsNoTracking()
            .Where(booking => booking.DriverId == driverId
                && booking.Status == BookingStatus.Confirmed
                && booking.TravelDate >= from
                && booking.TravelDate <= to)
            .OrderBy(booking => booking.TravelDate)
            .Select(booking => new DriverConfirmedDateResponse(
                booking.Id,
                booking.PublicCode,
                booking.TravelDate))
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(new DriverAvailabilityResponse(
            from,
            to,
            blockedDates,
            confirmedTrips));
    }

    private static async Task<IResult> BlockDate(
        DateOnly date,
        HttpResponse response,
        ICurrentActor actor,
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        NoStore(response);
        var driverId = await ResolveDriverIdAsync(actor, db, cancellationToken);
        if (driverId is null)
        {
            return TypedResults.NotFound();
        }

        if (await db.DriverAvailabilityBlocks.AnyAsync(
                block => block.DriverId == driverId && block.Date == date,
                cancellationToken))
        {
            return TypedResults.NoContent();
        }

        db.DriverAvailabilityBlocks.Add(new DriverAvailabilityBlock
        {
            DriverId = driverId.Value,
            Date = date,
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return TypedResults.NoContent();
        }
        catch (DbUpdateException exception) when (
            exception.IsUniqueViolation())
        {
            return TypedResults.NoContent();
        }
        catch (DbUpdateException exception) when (
            exception.IsCheckViolation(DriverConsoleDatabase.AvailabilityConflictConstraint))
        {
            return AvailabilityConflict();
        }
    }

    private static async Task<IResult> UnblockDate(
        DateOnly date,
        HttpResponse response,
        ICurrentActor actor,
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        NoStore(response);
        var driverId = await ResolveDriverIdAsync(actor, db, cancellationToken);
        if (driverId is null)
        {
            return TypedResults.NotFound();
        }

        var block = await db.DriverAvailabilityBlocks.SingleOrDefaultAsync(
            row => row.DriverId == driverId && row.Date == date,
            cancellationToken);
        if (block is not null)
        {
            db.DriverAvailabilityBlocks.Remove(block);
            await db.SaveChangesAsync(cancellationToken);
        }

        return TypedResults.NoContent();
    }

    private static async Task<IResult> GetProfile(
        HttpResponse response,
        ICurrentActor actor,
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        NoStore(response);
        var userId = actor.UserId;
        if (userId is null)
        {
            return TypedResults.Unauthorized();
        }

        var row = await db.Drivers
            .AsNoTracking()
            .Where(driver => driver.UserId == userId)
            .Select(driver => new
            {
                driver.DisplayName,
                driver.BioEn,
                driver.Languages,
                driver.Photo,
                driver.Status,
                Email = driver.User!.Email,
                Phone = driver.User.PhoneNumber,
            })
            .SingleOrDefaultAsync(cancellationToken);
        return row is null
            ? TypedResults.NotFound()
            : TypedResults.Ok(new DriverProfileResponse(
                row.DisplayName,
                row.BioEn,
                row.Languages,
                row.Photo,
                DriverStatusValue(row.Status),
                row.Email,
                row.Phone));
    }

    private static async Task<IResult> UpdateProfile(
        UpdateDriverProfileRequest request,
        HttpResponse response,
        ICurrentActor actor,
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        NoStore(response);
        var userId = actor.UserId;
        if (userId is null)
        {
            return TypedResults.Unauthorized();
        }

        var driver = await db.Drivers
            .Include(row => row.User)
            .SingleOrDefaultAsync(row => row.UserId == userId, cancellationToken);
        if (driver is null)
        {
            return TypedResults.NotFound();
        }

        driver.DisplayName = request.DisplayName.Trim();
        driver.BioEn = NullIfWhiteSpace(request.BioEn);
        driver.Languages = request.Languages
            .Select(language => language.Trim())
            .Where(language => language.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        driver.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync(cancellationToken);

        return TypedResults.Ok(new DriverProfileResponse(
            driver.DisplayName,
            driver.BioEn,
            driver.Languages,
            driver.Photo,
            DriverStatusValue(driver.Status),
            driver.User?.Email,
            driver.User?.PhoneNumber));
    }

    private static async Task<IResult> GetEarnings(
        HttpResponse response,
        ICurrentActor actor,
        AppDbContext db,
        CancellationToken cancellationToken,
        int page = 1,
        int pageSize = 20)
    {
        NoStore(response);
        if (!TryValidatePage(page, pageSize, out var problem))
        {
            return problem!;
        }

        var driverId = await ResolveDriverIdAsync(actor, db, cancellationToken);
        if (driverId is null)
        {
            return TypedResults.NotFound();
        }

        // A completed trip earns on its full price; a traveler cancellation
        // earns on whatever the penalty left with the platform after the refund.
        // Both carry a committed driver and a commission snapshot; every other
        // status either has no driver or retained no money for the driver.
        var rows = await db.Bookings
            .AsNoTracking()
            .Where(booking => booking.DriverId == driverId
                && (booking.Status == BookingStatus.Completed
                    || booking.Status == BookingStatus.CancelledByTraveler))
            .OrderByDescending(booking => booking.TravelDate)
            .ThenByDescending(booking => booking.Id)
            .Select(booking => new
            {
                booking.Id,
                booking.PublicCode,
                RouteTitle = booking.RouteProduct.TitleEn,
                booking.TravelDate,
                booking.Status,
                booking.CollectedBy,
                booking.CommissionPct,
                booking.TotalTetri,
                // Authoritative refund from the cancellation transition; null for
                // completed trips and for legacy cancellations written before the
                // refund column existed.
                RefundTetri = db.BookingStateTransitions
                    .Where(transition => transition.BookingId == booking.Id
                        && transition.ToStatus == BookingStatus.CancelledByTraveler)
                    .OrderByDescending(transition => transition.Id)
                    .Select(transition => transition.RefundTetri)
                    .FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        var bookingIds = rows.Select(row => row.Id).ToList();
        var payoutRows = await db.PayoutItems
            .AsNoTracking()
            .Where(item => bookingIds.Contains(item.BookingId))
            .Select(item => new
            {
                item.BookingId,
                item.PayoutId,
                item.Payout.PeriodFrom,
                item.Payout.PeriodTo,
                item.Payout.PaidAtUtc,
            })
            .ToListAsync(cancellationToken);
        var payoutByBooking = payoutRows.ToDictionary(row => row.BookingId);

        var calculated = new List<DriverEarningResponse>();
        foreach (var row in rows)
        {
            // Revenue the platform kept for this booking: the full price for a
            // completed trip, or the non-refunded remainder of a cancellation.
            // An unknown refund is treated as a full refund, so nothing is earned.
            var grossTetri = row.Status == BookingStatus.Completed
                ? row.TotalTetri
                : row.TotalTetri - (row.RefundTetri ?? row.TotalTetri);
            if (grossTetri <= 0)
            {
                continue;
            }

            var commissionPct = row.CommissionPct
                ?? throw new InvalidOperationException(
                    $"Booking {row.Id} has no commission snapshot.");
            var amounts = DriverEarningsCalculator.Calculate(
                grossTetri,
                commissionPct,
                row.CollectedBy);
            payoutByBooking.TryGetValue(row.Id, out var payout);
            calculated.Add(new DriverEarningResponse(
                row.Id,
                row.PublicCode,
                row.RouteTitle,
                row.TravelDate,
                StatusValue(row.Status),
                CollectedByValue(row.CollectedBy),
                commissionPct,
                amounts.GrossTetri,
                amounts.CommissionTetri,
                amounts.NetTetri,
                payout is null
                    ? "unassigned"
                    : payout.PaidAtUtc is null ? "pending" : "paid",
                payout?.PayoutId,
                payout?.PeriodFrom,
                payout?.PeriodTo,
                payout?.PaidAtUtc));
        }
        var items = calculated
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToList();

        return TypedResults.Ok(new DriverEarningsResponse(
            calculated.Count,
            page,
            pageSize,
            calculated.Sum(item => item.GrossTetri),
            calculated.Sum(item => item.CommissionTetri),
            calculated.Sum(item => item.NetTetri),
            calculated.Where(item => item.PayoutStatus == "unassigned").Sum(item => item.NetTetri),
            calculated.Where(item => item.PayoutStatus == "pending").Sum(item => item.NetTetri),
            calculated.Where(item => item.PayoutStatus == "paid").Sum(item => item.NetTetri),
            items));
    }

    private static async Task<long?> ResolveDriverIdAsync(
        ICurrentActor actor,
        AppDbContext db,
        CancellationToken cancellationToken)
    {
        if (actor.UserId is not { } userId)
        {
            return null;
        }

        return await db.Drivers
            .AsNoTracking()
            .Where(driver => driver.UserId == userId)
            .Select(driver => (long?)driver.Id)
            .SingleOrDefaultAsync(cancellationToken);
    }

    private static bool TryValidatePage(int page, int pageSize, out IResult? problem)
    {
        if (page < 1 || pageSize is < 1 or > MaxPageSize)
        {
            problem = TypedResults.Problem(
                title: "Invalid pagination.",
                detail: $"Page must be positive and pageSize must be between 1 and {MaxPageSize}.",
                statusCode: StatusCodes.Status400BadRequest);
            return false;
        }

        problem = null;
        return true;
    }

    private static IResult AvailabilityConflict() => TypedResults.Problem(
        title: "This date has a confirmed trip.",
        detail: "The date cannot be blocked while the trip is confirmed. Contact operations for help.",
        statusCode: StatusCodes.Status409Conflict);

    private static string? NullIfWhiteSpace(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static void NoStore(HttpResponse response) => response.Headers.CacheControl = "no-store";

    private static string DriverStatusValue(DriverStatus status) => status switch
    {
        DriverStatus.Applied => "applied",
        DriverStatus.Vetting => "vetting",
        DriverStatus.Active => "active",
        DriverStatus.Suspended => "suspended",
        DriverStatus.Offboarded => "offboarded",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    private static string StatusValue(BookingStatus status) => status switch
    {
        BookingStatus.PendingPayment => "pending_payment",
        BookingStatus.PendingConfirmation => "pending_confirmation",
        BookingStatus.Confirmed => "confirmed",
        BookingStatus.Declined => "declined",
        BookingStatus.Expired => "expired",
        BookingStatus.Abandoned => "abandoned",
        BookingStatus.CancelledByTraveler => "cancelled_by_traveler",
        BookingStatus.CancelledByDriver => "cancelled_by_driver",
        BookingStatus.Completed => "completed",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    private static string CollectedByValue(CollectedBy collectedBy) => collectedBy switch
    {
        CollectedBy.Platform => "platform",
        CollectedBy.Driver => "driver",
        _ => throw new ArgumentOutOfRangeException(nameof(collectedBy), collectedBy, null),
    };

    private static string PaymentMethodValue(PaymentMethod paymentMethod) => paymentMethod switch
    {
        PaymentMethod.Online => "online",
        PaymentMethod.Offline => "offline",
        _ => throw new ArgumentOutOfRangeException(nameof(paymentMethod), paymentMethod, null),
    };
}
