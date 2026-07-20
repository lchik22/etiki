using System.Net.Http.Json;
using Api.Domain;
using Api.Infrastructure;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Api.Modules.Catalog;

public sealed class NbgOptions
{
    public const string SectionName = "Nbg";

    public string RatesUrl { get; set; } = string.Empty;
}

public interface IFxRateImporter
{
    [DisableConcurrentExecution(timeoutInSeconds: 300)]
    Task ImportLatestAsync(CancellationToken cancellationToken = default);
}

public sealed class NbgFxRateImporter(
    HttpClient httpClient,
    AppDbContext db,
    IOptions<NbgOptions> options,
    ILogger<NbgFxRateImporter> logger) : IFxRateImporter
{
    private static readonly string[] RequiredCurrencies = ["EUR", "USD"];

    public async Task ImportLatestAsync(CancellationToken cancellationToken = default)
    {
        var publications = await httpClient.GetFromJsonAsync<List<NbgPublication>>(
            options.Value.RatesUrl,
            cancellationToken);
        if (publications is not [var publication])
        {
            throw new InvalidDataException("The NBG rates response must contain one publication.");
        }

        var rateDate = DateOnly.FromDateTime(publication.Date.UtcDateTime);
        var normalized = RequiredCurrencies.Select(code => Normalize(publication, code, rateDate)).ToList();

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var existing = await db.FxRates
            .Where(rate => rate.RateDate == rateDate && RequiredCurrencies.Contains(rate.CurrencyCode))
            .ToDictionaryAsync(rate => rate.CurrencyCode, StringComparer.Ordinal, cancellationToken);

        var importedAtUtc = DateTime.UtcNow;
        foreach (var item in normalized)
        {
            if (existing.TryGetValue(item.CurrencyCode, out var rate))
            {
                rate.GelPerUnit = item.GelPerUnit;
                rate.ImportedAtUtc = importedAtUtc;
            }
            else
            {
                db.FxRates.Add(new FxRate
                {
                    RateDate = rateDate,
                    CurrencyCode = item.CurrencyCode,
                    GelPerUnit = item.GelPerUnit,
                    ImportedAtUtc = importedAtUtc,
                });
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        logger.LogInformation("Imported NBG display rates effective {RateDate}", rateDate);
    }

    private static NormalizedRate Normalize(
        NbgPublication publication,
        string currencyCode,
        DateOnly publicationDate)
    {
        var entries = publication.Currencies
            .Where(item => string.Equals(item.Code, currencyCode, StringComparison.Ordinal))
            .ToList();
        if (entries is not [var entry])
        {
            throw new InvalidDataException($"The NBG rates response must contain one {currencyCode} entry.");
        }

        if (entry.Quantity <= 0 || entry.Rate <= 0)
        {
            throw new InvalidDataException($"The NBG {currencyCode} rate and quantity must be positive.");
        }

        if (DateOnly.FromDateTime(entry.ValidFromDate.UtcDateTime) != publicationDate)
        {
            throw new InvalidDataException($"The NBG {currencyCode} effective date does not match the publication.");
        }

        return new NormalizedRate(currencyCode, entry.Rate / entry.Quantity);
    }

    private sealed record NbgPublication(DateTimeOffset Date, IReadOnlyList<NbgCurrency> Currencies);

    private sealed record NbgCurrency(
        string Code,
        int Quantity,
        decimal Rate,
        DateTimeOffset ValidFromDate);

    private sealed record NormalizedRate(string CurrencyCode, decimal GelPerUnit);
}
