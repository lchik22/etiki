using Api.Domain;
using Api.Infrastructure;
using Api.Modules.Identity;
using Microsoft.EntityFrameworkCore;

namespace Api.Modules.Compliance;

public enum TravelerErasureOutcome
{
    Erased,
    NotFound,
    ActiveBookings,
    ProtectedAccount,
}

public sealed record TravelerErasureResult(
    TravelerErasureOutcome Outcome,
    TravelerErasure? Erasure = null);

public interface ITravelerErasureService
{
    Task<TravelerErasureResult> EraseAsync(
        string email,
        long executedByUserId,
        CancellationToken cancellationToken = default);
}

public sealed class TravelerErasureService(
    AppDbContext db,
    TimeProvider timeProvider) : ITravelerErasureService
{
    private const string RedactedAuditJson = "{\"redacted\":true}";

    public async Task<TravelerErasureResult> EraseAsync(
        string email,
        long executedByUserId,
        CancellationToken cancellationToken = default)
    {
        var normalizedEmail = email.Trim().ToUpperInvariant();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var account = await db.Users.SingleOrDefaultAsync(
            user => user.NormalizedEmail == normalizedEmail,
            cancellationToken);
        if (account is not null && await HasProtectedRoleAsync(account.Id, cancellationToken))
        {
            return new(TravelerErasureOutcome.ProtectedAccount);
        }

        var bookings = await db.Bookings
            .Where(booking =>
                booking.PersonalDataErasedAtUtc == null
                && booking.ContactEmail.ToUpper() == normalizedEmail)
            .OrderBy(booking => booking.Id)
            .ToListAsync(cancellationToken);
        if (bookings.Any(booking => !BookingTransitionMatrix.IsTerminal(booking.Status)))
        {
            return new(TravelerErasureOutcome.ActiveBookings);
        }

        var bookingIds = bookings.Select(booking => booking.Id).ToHashSet();
        var reviews = await db.Reviews
            .Where(review => bookingIds.Contains(review.BookingId))
            .ToListAsync(cancellationToken);
        var transitions = await db.BookingStateTransitions
            .Where(row => bookingIds.Contains(row.BookingId) && row.Note != null)
            .ToListAsync(cancellationToken);
        var consents = await db.ConsentRecords
            .Where(row =>
                (row.SubjectEmail != null && row.SubjectEmail.ToUpper() == normalizedEmail)
                || (row.BookingId.HasValue && bookingIds.Contains(row.BookingId.Value)))
            .ToListAsync(cancellationToken);
        var customTrips = await db.CustomTripRequests
            .Where(request => request.Email.ToUpper() == normalizedEmail)
            .ToListAsync(cancellationToken);
        var emailLogs = await db.EmailLogs
            .Where(log =>
                log.To.ToUpper() == normalizedEmail
                || (log.BookingId.HasValue && bookingIds.Contains(log.BookingId.Value)))
            .ToListAsync(cancellationToken);

        if (account is null
            && bookings.Count == 0
            && consents.Count == 0
            && customTrips.Count == 0
            && emailLogs.Count == 0)
        {
            return new(TravelerErasureOutcome.NotFound);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;
        var bookingAliases = bookings.ToDictionary(
            booking => booking.Id,
            booking => $"erased-booking-{booking.Id}@example.invalid");

        foreach (var booking in bookings)
        {
            booking.ContactName = "Erased";
            booking.ContactEmail = bookingAliases[booking.Id];
            booking.ContactPhone = "Erased";
            booking.PickupText = "Erased";
            booking.DropoffText = null;
            booking.FlightNumber = null;
            booking.Notes = null;
            booking.AdminNotes = null;
            booking.PersonalDataErasedAtUtc = now;
            booking.UpdatedAtUtc = now;
        }

        foreach (var review in reviews)
        {
            review.Text = "";
            if (review.Status == ReviewStatus.Rejected)
            {
                review.RejectionReason = "erased";
            }
        }

        foreach (var transition in transitions)
        {
            transition.Note = null;
        }

        foreach (var consent in consents.Where(row => row.SubjectEmail is not null))
        {
            consent.SubjectEmail = consent.BookingId is { } bookingId
                && bookingAliases.TryGetValue(bookingId, out var bookingAlias)
                    ? bookingAlias.ToUpperInvariant()
                    : $"ERASED-CONSENT-{consent.Id}@EXAMPLE.INVALID";
        }

        foreach (var request in customTrips)
        {
            request.Name = "Erased";
            request.Email = $"erased-request-{request.Id}@example.invalid";
            request.Phone = "Erased";
            request.Description = "";
            request.DateFrom = null;
            request.DateTo = null;
            request.Pax = null;
            request.BudgetTetri = null;
            request.UpdatedAtUtc = now;
        }

        foreach (var emailLog in emailLogs)
        {
            emailLog.To = $"erased-email-{emailLog.Id}@example.invalid";
        }

        if (account is not null)
        {
            var refreshTokens = await db.RefreshTokens
                .Where(token => token.UserId == account.Id)
                .ToListAsync(cancellationToken);
            var userClaims = await db.UserClaims
                .Where(claim => claim.UserId == account.Id)
                .ToListAsync(cancellationToken);
            var userLogins = await db.UserLogins
                .Where(login => login.UserId == account.Id)
                .ToListAsync(cancellationToken);
            var userTokens = await db.UserTokens
                .Where(token => token.UserId == account.Id)
                .ToListAsync(cancellationToken);
            var userRoles = await db.UserRoles
                .Where(role => role.UserId == account.Id)
                .ToListAsync(cancellationToken);

            AnonymizeAccount(account, now);
            db.RefreshTokens.RemoveRange(refreshTokens);
            db.UserClaims.RemoveRange(userClaims);
            db.UserLogins.RemoveRange(userLogins);
            db.UserTokens.RemoveRange(userTokens);
            db.UserRoles.RemoveRange(userRoles);
        }

        await LockAndRedactOutboxAsync(
            bookingIds,
            customTrips.Select(request => request.Id).ToHashSet(),
            cancellationToken);
        await RedactHistoricalAuditAsync(
            customTrips.Select(request => request.Id).ToHashSet(),
            reviews.Select(review => review.Id).ToHashSet(),
            cancellationToken);

        var erasure = new TravelerErasure
        {
            ExecutedByUserId = executedByUserId,
            AccountCount = account is null ? 0 : 1,
            BookingCount = bookings.Count,
            ReviewCount = reviews.Count,
            CustomTripRequestCount = customTrips.Count,
            ConsentRecordCount = consents.Count,
            EmailLogCount = emailLogs.Count,
            AtUtc = now,
        };
        db.TravelerErasures.Add(erasure);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(TravelerErasureOutcome.Erased, erasure);
    }

    private async Task<bool> HasProtectedRoleAsync(
        long userId,
        CancellationToken cancellationToken)
    {
        var protectedRoles = new[]
        {
            RoleNames.Admin.ToUpperInvariant(),
            RoleNames.Driver.ToUpperInvariant(),
        };
        return await (
            from userRole in db.UserRoles
            join role in db.Roles on userRole.RoleId equals role.Id
            where userRole.UserId == userId
                && role.NormalizedName != null
                && protectedRoles.Contains(role.NormalizedName)
            select userRole).AnyAsync(cancellationToken);
    }

    private static void AnonymizeAccount(AppUser account, DateTime now)
    {
        var alias = $"erased-user-{account.Id}@example.invalid";
        account.UserName = alias;
        account.NormalizedUserName = alias.ToUpperInvariant();
        account.Email = alias;
        account.NormalizedEmail = alias.ToUpperInvariant();
        account.EmailConfirmed = false;
        account.PhoneNumber = null;
        account.PhoneNumberConfirmed = false;
        account.PasswordHash = null;
        account.SecurityStamp = Guid.NewGuid().ToString("N");
        account.ConcurrencyStamp = Guid.NewGuid().ToString("N");
        account.TwoFactorEnabled = false;
        account.LockoutEnabled = true;
        account.LockoutEnd = new DateTimeOffset(now.AddYears(100));
        account.AccessFailedCount = 0;
    }

    private async Task LockAndRedactOutboxAsync(
        IReadOnlySet<long> bookingIds,
        IReadOnlySet<long> customTripIds,
        CancellationToken cancellationToken)
    {
        if (bookingIds.Count == 0 && customTripIds.Count == 0)
        {
            return;
        }

        var bookingIdArray = bookingIds.ToArray();
        var customTripIdArray = customTripIds.ToArray();
        var rows = await db.OutboxMessages
            .FromSqlInterpolated($$"""
                SELECT * FROM "OutboxMessages"
                WHERE ("PayloadJson" ->> 'bookingId')::bigint = ANY ({{bookingIdArray}})
                   OR ("PayloadJson" ->> 'requestId')::bigint = ANY ({{customTripIdArray}})
                FOR UPDATE
                """)
            .ToListAsync(cancellationToken);
        foreach (var row in rows)
        {
            row.LastError = null;
        }
    }

    private async Task RedactHistoricalAuditAsync(
        IReadOnlySet<long> customTripIds,
        IReadOnlySet<long> reviewIds,
        CancellationToken cancellationToken)
    {
        if (customTripIds.Count == 0 && reviewIds.Count == 0)
        {
            return;
        }

        var entries = await db.AuditLog
            .Where(entry =>
                (entry.Entity == nameof(CustomTripRequest)
                    && customTripIds.Contains(entry.EntityId))
                || (entry.Entity == nameof(Review)
                    && reviewIds.Contains(entry.EntityId)))
            .ToListAsync(cancellationToken);
        foreach (var entry in entries)
        {
            entry.DiffJson = RedactedAuditJson;
        }
    }

}
