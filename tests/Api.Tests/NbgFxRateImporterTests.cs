using System.Net;
using System.Net.Http.Json;
using Api.Infrastructure;
using Api.Modules.Catalog;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Api.Tests;

[Collection(PostgresCollection.Name)]
public class NbgFxRateImporterTests(PostgresApiFactory factory)
{
    [Fact]
    public async Task ImportLatest_ShouldNormalizeQuantity_AndUpdateSameDateWithoutDuplicates()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var rateDate = new DateOnly(2099, 1, 2);
        await db.FxRates.Where(rate => rate.RateDate == rateDate).ExecuteDeleteAsync();

        var handler = new QueueHandler(
            RatesResponse(rateDate, eurRate: 3.0m, eurQuantity: 1, usdRate: 25.0m, usdQuantity: 10),
            RatesResponse(rateDate, eurRate: 3.1m, eurQuantity: 1, usdRate: 26.0m, usdQuantity: 10));
        var importer = CreateImporter(db, handler);

        await importer.ImportLatestAsync();
        await importer.ImportLatestAsync();

        var rates = await db.FxRates
            .AsNoTracking()
            .Where(rate => rate.RateDate == rateDate)
            .OrderBy(rate => rate.CurrencyCode)
            .ToListAsync();
        rates.Should().HaveCount(2);
        rates.Single(rate => rate.CurrencyCode == "EUR").GelPerUnit.Should().Be(3.1m);
        rates.Single(rate => rate.CurrencyCode == "USD").GelPerUnit.Should().Be(2.6m);
    }

    [Fact]
    public async Task ImportLatest_ShouldRejectPartialPublication_WithoutWritingEitherRate()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var rateDate = new DateOnly(2099, 1, 3);
        await db.FxRates.Where(rate => rate.RateDate == rateDate).ExecuteDeleteAsync();

        var response = new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new[]
            {
                new
                {
                    date = AtUtc(rateDate),
                    currencies = new[]
                    {
                        new { code = "USD", quantity = 1, rate = 2.5m, validFromDate = AtUtc(rateDate) },
                    },
                },
            }),
        };
        var importer = CreateImporter(db, new QueueHandler(response));

        var act = () => importer.ImportLatestAsync();

        await act.Should().ThrowAsync<InvalidDataException>();
        (await db.FxRates.CountAsync(rate => rate.RateDate == rateDate)).Should().Be(0);
    }

    private static NbgFxRateImporter CreateImporter(AppDbContext db, HttpMessageHandler handler) => new(
        new HttpClient(handler),
        db,
        Options.Create(new NbgOptions { RatesUrl = "https://rates.example.test/latest" }),
        NullLogger<NbgFxRateImporter>.Instance);

    private static HttpResponseMessage RatesResponse(
        DateOnly rateDate,
        decimal eurRate,
        int eurQuantity,
        decimal usdRate,
        int usdQuantity) => new(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(new[]
            {
                new
                {
                    date = AtUtc(rateDate),
                    currencies = new[]
                    {
                        new { code = "EUR", quantity = eurQuantity, rate = eurRate, validFromDate = AtUtc(rateDate) },
                        new { code = "USD", quantity = usdQuantity, rate = usdRate, validFromDate = AtUtc(rateDate) },
                    },
                },
            }),
        };

    private static DateTimeOffset AtUtc(DateOnly date) =>
        new(date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc));

    private sealed class QueueHandler(params HttpResponseMessage[] responses) : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses = new(responses);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            request.RequestUri.Should().Be("https://rates.example.test/latest");
            return Task.FromResult(_responses.Dequeue());
        }
    }
}
