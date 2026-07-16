using System.Security.Cryptography;
using System.Text;
using Api.Domain;
using Api.Infrastructure;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Modules.Notifications;

public sealed record TelegramLinkIssueResult(string Url, DateTime ExpiresAtUtc);

public sealed record TelegramLinkStatusResult(bool Linked);

public enum TelegramLinkRedeemOutcome
{
    Linked = 1,
    Invalid = 2,
    Expired = 3,
    ChatAlreadyLinked = 4,
}

public interface ITelegramLinkService
{
    Task<TelegramLinkIssueResult?> IssueAsync(long userId, CancellationToken cancellationToken = default);

    Task<TelegramLinkRedeemOutcome> RedeemAsync(
        string parameter,
        long telegramChatId,
        CancellationToken cancellationToken = default);
}

public sealed class TelegramLinkService(
    AppDbContext db,
    IOptions<TelegramOptions> options) : ITelegramLinkService
{
    private const string ParameterPrefix = "link_";

    public async Task<TelegramLinkIssueResult?> IssueAsync(
        long userId,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var driver = await db.Drivers
            .FromSqlInterpolated($"""
                SELECT * FROM "Drivers"
                WHERE "UserId" = {userId}
                FOR UPDATE
                """)
            .SingleOrDefaultAsync(cancellationToken);
        if (driver is null)
        {
            return null;
        }

        var botUsername = options.Value.BotUsername?.Trim().TrimStart('@');
        if (string.IsNullOrWhiteSpace(botUsername))
        {
            throw new InvalidOperationException("Telegram bot username is not configured.");
        }

        var rawCode = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var now = DateTime.UtcNow;
        var expiresAtUtc = now.AddMinutes(options.Value.LinkCodeLifetimeMinutes);
        var code = await db.TelegramLinkCodes.SingleOrDefaultAsync(
            row => row.DriverId == driver.Id, cancellationToken);
        if (code is null)
        {
            code = new TelegramLinkCode { DriverId = driver.Id };
            db.TelegramLinkCodes.Add(code);
        }

        code.CodeHash = Hash(rawCode);
        code.CreatedAtUtc = now;
        code.ExpiresAtUtc = expiresAtUtc;
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new TelegramLinkIssueResult(
            $"https://t.me/{botUsername}?start={ParameterPrefix}{rawCode}",
            expiresAtUtc);
    }

    public async Task<TelegramLinkRedeemOutcome> RedeemAsync(
        string parameter,
        long telegramChatId,
        CancellationToken cancellationToken = default)
    {
        if (!parameter.StartsWith(ParameterPrefix, StringComparison.Ordinal)
            || parameter.Length <= ParameterPrefix.Length)
        {
            return TelegramLinkRedeemOutcome.Invalid;
        }

        var hash = Hash(parameter[ParameterPrefix.Length..]);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var code = await db.TelegramLinkCodes
            .FromSqlInterpolated($"""
                SELECT * FROM "TelegramLinkCodes"
                WHERE "CodeHash" = {hash}
                FOR UPDATE
                """)
            .SingleOrDefaultAsync(cancellationToken);
        if (code is null)
        {
            return TelegramLinkRedeemOutcome.Invalid;
        }

        if (code.ExpiresAtUtc <= DateTime.UtcNow)
        {
            db.TelegramLinkCodes.Remove(code);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return TelegramLinkRedeemOutcome.Expired;
        }

        var chatOwnedByAnotherDriver = await db.Drivers.AnyAsync(
            driver => driver.TelegramChatId == telegramChatId && driver.Id != code.DriverId,
            cancellationToken);
        if (chatOwnedByAnotherDriver)
        {
            return TelegramLinkRedeemOutcome.ChatAlreadyLinked;
        }

        var driverToLink = await db.Drivers.SingleAsync(driver => driver.Id == code.DriverId, cancellationToken);
        driverToLink.TelegramChatId = telegramChatId;
        db.TelegramLinkCodes.Remove(code);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return TelegramLinkRedeemOutcome.Linked;
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation())
        {
            await transaction.RollbackAsync(cancellationToken);
            return TelegramLinkRedeemOutcome.ChatAlreadyLinked;
        }
    }

    private static string Hash(string value) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}
