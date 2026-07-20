using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Api.Domain;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

[Collection(PostgresCollection.Name)]
public class AdminCatalogEndpointsTests(PostgresApiFactory factory)
{
    private record AuthUser(long Id, string Email, string[] Roles);

    private record AuthResult(string AccessToken, DateTime ExpiresAtUtc, AuthUser User);

    private record PlaceDto(long Id, string Slug, string NameEn, string Region);

    private record RouteStopDto(int Order, long PlaceId, string PlaceNameEn, int StayMinutes, string? NoteEn);

    private record RoutePriceDto(long VehicleClassId, string VehicleClassCode, int PriceTetri);

    private record RouteDetailDto(
        long Id, string Slug, string TitleEn, string SummaryEn, string Type, decimal DurationHours,
        long DeparturePlaceId, bool Published, List<RouteStopDto> Stops, List<RoutePriceDto> Prices);

    private record VehicleClassDto(long Id, string Code, string NameEn, int MinPax, int MaxPax);

    private record PublicPriceDto(string VehicleClassCode, int PriceTetri, string PriceGel);

    private record PublicStopDto(int Order, int StayMinutes, PublicPlaceDto Place);

    private record PublicPlaceDto(string Slug, string NameEn);

    private record PublicRouteDetailDto(
        string Slug, string TitleEn, List<PublicStopDto> Stops, List<PublicPriceDto> Prices);

    private record AuditEntryDto(long? AdminUserId, string Action, string Entity, long EntityId);

    private record AuditListDto(int Total, List<AuditEntryDto> Items);

    [Fact]
    public async Task AdminCatalog_ShouldReject_AnonymousAndDriver()
    {
        using var client = CreateClient();
        var anonymous = await client.GetAsync("/api/v1/admin/catalog/places");
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var driverToken = await CreateDriverAndLoginAsync(client);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/admin/catalog/places");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", driverToken);
        var asDriver = await client.SendAsync(request);
        asDriver.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CreateRouteWithPrices_ShouldAppearOnPublicApi_WithGelFormatting()
    {
        using var client = CreateClient();
        var (token, adminId) = await LoginAsAdminAsync(client);
        Authorize(client, token);

        var suffix = Guid.NewGuid().ToString("n")[..8];
        var tbilisi = await CreatePlaceAsync(client, $"tbilisi-{suffix}", "Tbilisi");
        var ananuri = await CreatePlaceAsync(client, $"ananuri-{suffix}", "Ananuri Fortress");
        var kazbegi = await CreatePlaceAsync(client, $"kazbegi-{suffix}", "Kazbegi (Stepantsminda)");

        var createRoute = await client.PostAsJsonAsync("/api/v1/admin/catalog/routes", new
        {
            slug = $"kazbegi-day-trip-{suffix}",
            titleEn = "Kazbegi day trip",
            summaryEn = "Full-day trip along the Georgian Military Highway.",
            type = "day_trip",
            durationHours = 10,
            departurePlaceId = tbilisi.Id,
            published = true,
        });
        createRoute.StatusCode.Should().Be(HttpStatusCode.Created);
        var route = (await createRoute.Content.ReadFromJsonAsync<RouteDetailDto>())!;

        var setStops = await client.PutAsJsonAsync($"/api/v1/admin/catalog/routes/{route.Id}/stops", new
        {
            stops = new object[]
            {
                new { placeId = ananuri.Id, stayMinutes = 45, noteEn = "Fortress and reservoir viewpoint" },
                new { placeId = kazbegi.Id, stayMinutes = 180, noteEn = (string?)null },
            },
        });
        setStops.StatusCode.Should().Be(HttpStatusCode.OK);

        var classes = (await client.GetFromJsonAsync<List<VehicleClassDto>>(
            "/api/v1/admin/catalog/vehicle-classes"))!;
        classes.Should().HaveCount(3);

        var setPrices = await client.PutAsJsonAsync($"/api/v1/admin/catalog/routes/{route.Id}/prices", new
        {
            prices = classes.Select((c, index) => new
            {
                vehicleClassId = c.Id,
                priceTetri = 35000 + (index * 5050),
            }).ToArray(),
        });
        setPrices.StatusCode.Should().Be(HttpStatusCode.OK);

        // The public catalog must now serve the route with formatted GEL prices.
        var publicDetail = await client.GetFromJsonAsync<PublicRouteDetailDto>(
            $"/api/v1/routes/kazbegi-day-trip-{suffix}");
        publicDetail!.Stops.Select(s => s.Place.NameEn).Should()
            .ContainInOrder("Ananuri Fortress", "Kazbegi (Stepantsminda)");
        publicDetail.Prices.Should().HaveCount(3);
        publicDetail.Prices.Single(p => p.PriceTetri == 35000).PriceGel.Should().Be("350.00");
        publicDetail.Prices.Single(p => p.PriceTetri == 40050).PriceGel.Should().Be("400.50");

        // Every admin action above must be attributed to the signed-in admin.
        var audit = await client.GetFromJsonAsync<AuditListDto>(
            $"/api/v1/admin/audit?entity={nameof(RouteProduct)}&entityId={route.Id}");
        audit!.Items.Should().NotBeEmpty();
        audit.Items.Should().OnlyContain(e => e.AdminUserId == adminId);
    }

    [Fact]
    public async Task UnpublishedRoute_ShouldStayHidden_FromPublicApi()
    {
        using var client = CreateClient();
        var (token, _) = await LoginAsAdminAsync(client);
        Authorize(client, token);

        var suffix = Guid.NewGuid().ToString("n")[..8];
        var place = await CreatePlaceAsync(client, $"draft-departure-{suffix}", "Draft departure");
        var createRoute = await client.PostAsJsonAsync("/api/v1/admin/catalog/routes", new
        {
            slug = $"draft-route-{suffix}",
            titleEn = "Draft route",
            summaryEn = "Not ready yet.",
            type = "transfer",
            durationHours = 1,
            departurePlaceId = place.Id,
            published = false,
        });
        createRoute.StatusCode.Should().Be(HttpStatusCode.Created);

        var publicDetail = await client.GetAsync($"/api/v1/routes/draft-route-{suffix}");
        publicDetail.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CreatePlace_ShouldConflict_OnDuplicateSlug()
    {
        using var client = CreateClient();
        var (token, _) = await LoginAsAdminAsync(client);
        Authorize(client, token);

        var slug = $"dup-place-{Guid.NewGuid():n}";
        (await CreatePlaceAsync(client, slug, "First")).Id.Should().BePositive();

        var duplicate = await client.PostAsJsonAsync("/api/v1/admin/catalog/places", new
        {
            slug,
            nameEn = "Second",
            region = "Test",
            tags = Array.Empty<string>(),
            photos = Array.Empty<string>(),
        });
        duplicate.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task DeletePlace_ShouldConflict_WhenReferencedByRoute()
    {
        using var client = CreateClient();
        var (token, _) = await LoginAsAdminAsync(client);
        Authorize(client, token);

        var suffix = Guid.NewGuid().ToString("n")[..8];
        var place = await CreatePlaceAsync(client, $"referenced-{suffix}", "Referenced");
        var createRoute = await client.PostAsJsonAsync("/api/v1/admin/catalog/routes", new
        {
            slug = $"referencing-route-{suffix}",
            titleEn = "Referencing route",
            summaryEn = "Holds a departure reference.",
            type = "transfer",
            durationHours = 1,
            departurePlaceId = place.Id,
            published = false,
        });
        createRoute.StatusCode.Should().Be(HttpStatusCode.Created);

        var delete = await client.DeleteAsync($"/api/v1/admin/catalog/places/{place.Id}");
        delete.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task ReplaceStops_ShouldRenumberFromOne_OnEveryReplace()
    {
        using var client = CreateClient();
        var (token, _) = await LoginAsAdminAsync(client);
        Authorize(client, token);

        var suffix = Guid.NewGuid().ToString("n")[..8];
        var departure = await CreatePlaceAsync(client, $"stops-departure-{suffix}", "Departure");
        var first = await CreatePlaceAsync(client, $"stops-first-{suffix}", "First");
        var second = await CreatePlaceAsync(client, $"stops-second-{suffix}", "Second");

        var createRoute = await client.PostAsJsonAsync("/api/v1/admin/catalog/routes", new
        {
            slug = $"stops-route-{suffix}",
            titleEn = "Stops route",
            summaryEn = "Stop ordering behavior.",
            type = "day_trip",
            durationHours = 8,
            departurePlaceId = departure.Id,
            published = false,
        });
        var route = (await createRoute.Content.ReadFromJsonAsync<RouteDetailDto>())!;

        await ReplaceStopsAsync(client, route.Id, [first.Id, second.Id]);
        var reversed = await ReplaceStopsAsync(client, route.Id, [second.Id, first.Id]);

        reversed.Stops.Select(s => s.Order).Should().ContainInOrder(1, 2);
        reversed.Stops.Select(s => s.PlaceId).Should().ContainInOrder(second.Id, first.Id);
    }

    [Fact]
    public async Task ReplacePrices_ShouldUpdateAndRemoveEntries()
    {
        using var client = CreateClient();
        var (token, _) = await LoginAsAdminAsync(client);
        Authorize(client, token);

        var suffix = Guid.NewGuid().ToString("n")[..8];
        var departure = await CreatePlaceAsync(client, $"prices-departure-{suffix}", "Departure");
        var createRoute = await client.PostAsJsonAsync("/api/v1/admin/catalog/routes", new
        {
            slug = $"prices-route-{suffix}",
            titleEn = "Prices route",
            summaryEn = "Price replacement behavior.",
            type = "transfer",
            durationHours = 1,
            departurePlaceId = departure.Id,
            published = false,
        });
        var route = (await createRoute.Content.ReadFromJsonAsync<RouteDetailDto>())!;

        var classes = (await client.GetFromJsonAsync<List<VehicleClassDto>>(
            "/api/v1/admin/catalog/vehicle-classes"))!;

        await client.PutAsJsonAsync($"/api/v1/admin/catalog/routes/{route.Id}/prices", new
        {
            prices = new[]
            {
                new { vehicleClassId = classes[0].Id, priceTetri = 10000 },
                new { vehicleClassId = classes[1].Id, priceTetri = 15000 },
            },
        });

        var narrowed = await client.PutAsJsonAsync($"/api/v1/admin/catalog/routes/{route.Id}/prices", new
        {
            prices = new[] { new { vehicleClassId = classes[0].Id, priceTetri = 12000 } },
        });
        var detail = (await narrowed.Content.ReadFromJsonAsync<RouteDetailDto>())!;

        detail.Prices.Should().ContainSingle();
        detail.Prices[0].VehicleClassId.Should().Be(classes[0].Id);
        detail.Prices[0].PriceTetri.Should().Be(12000);
    }

    // -- Helpers -------------------------------------------------------------

    private HttpClient CreateClient() => factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = false,
    });

    private static void Authorize(HttpClient client, string token) =>
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

    private static async Task<(string Token, long AdminId)> LoginAsAdminAsync(HttpClient client)
    {
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = PostgresApiFactory.AdminEmail,
            password = PostgresApiFactory.AdminPassword,
            turnstileToken = "verified-token",
        });
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var auth = (await login.Content.ReadFromJsonAsync<AuthResult>())!;
        return (auth.AccessToken, auth.User.Id);
    }

    private async Task<string> CreateDriverAndLoginAsync(HttpClient client)
    {
        var email = $"catalog-driver-{Guid.NewGuid():n}@example.test";
        const string password = "Driver#Pass1";
        using (var scope = factory.Services.CreateScope())
        {
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true };
            (await userManager.CreateAsync(user, password)).Succeeded.Should().BeTrue();
            (await userManager.AddToRoleAsync(user, RoleNames.Driver)).Succeeded.Should().BeTrue();
        }

        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password, turnstileToken = "verified-token" });
        return (await login.Content.ReadFromJsonAsync<AuthResult>())!.AccessToken;
    }

    private static async Task<PlaceDto> CreatePlaceAsync(HttpClient client, string slug, string nameEn)
    {
        var response = await client.PostAsJsonAsync("/api/v1/admin/catalog/places", new
        {
            slug,
            nameEn,
            region = "Mtskheta-Mtianeti",
            tags = new[] { "test" },
            photos = Array.Empty<string>(),
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<PlaceDto>())!;
    }

    private static async Task<RouteDetailDto> ReplaceStopsAsync(
        HttpClient client, long routeId, long[] placeIds)
    {
        var response = await client.PutAsJsonAsync($"/api/v1/admin/catalog/routes/{routeId}/stops", new
        {
            stops = placeIds.Select(id => new { placeId = id, stayMinutes = 30, noteEn = (string?)null })
                .ToArray(),
        });
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<RouteDetailDto>())!;
    }
}
