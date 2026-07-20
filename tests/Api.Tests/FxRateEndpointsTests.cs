using System.Net.Http.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Modules.Catalog;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

[Collection(PostgresCollection.Name)]
public class FxRateEndpointsTests(PostgresApiFactory factory)
{
    [Fact]
    public async Task GetLatestFxRates_ShouldReturnLatestCompletePair()
    {
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.FxRates.ExecuteDeleteAsync();
            db.FxRates.AddRange(
                new FxRate
                {
                    RateDate = new DateOnly(2099, 1, 2),
                    CurrencyCode = "EUR",
                    GelPerUnit = 3.1m,
                },
                new FxRate
                {
                    RateDate = new DateOnly(2099, 1, 2),
                    CurrencyCode = "USD",
                    GelPerUnit = 2.5m,
                },
                new FxRate
                {
                    RateDate = new DateOnly(2099, 1, 3),
                    CurrencyCode = "USD",
                    GelPerUnit = 2.6m,
                });
            await db.SaveChangesAsync();
        }

        using var client = factory.CreateClient();
        var response = await client.GetFromJsonAsync<FxRatesResponse>("/api/v1/fx-rates");

        response!.RateDate.Should().Be(new DateOnly(2099, 1, 2));
        response.Rates.Select(rate => rate.CurrencyCode).Should().Equal("EUR", "USD");
        response.Rates.Single(rate => rate.CurrencyCode == "USD").GelPerUnit.Should().Be(2.5m);
    }
}
