using System.Net;
using System.Net.Http.Json;
using Api.Modules.Catalog.Import;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

[Collection(PostgresCollection.Name)]
public class CatalogImporterTests(PostgresApiFactory factory)
{
    private record AuthResult(string AccessToken);

    private record PublicPriceDto(string VehicleClassCode, int PriceTetri, string PriceGel);

    private record PublicStopDto(int Order, int StayMinutes);

    private record PublicRouteDetailDto(string Slug, List<PublicStopDto> Stops, List<PublicPriceDto> Prices);

    [Fact]
    public async Task Import_ShouldCreateEverything_AndBeIdempotent()
    {
        var s = Suffix();
        var files = FullSeedSet(s);

        var first = await RunAsync(files);
        first.Applied.Should().BeTrue();
        FileReport(first, "places.csv").Created.Should().Be(2);
        FileReport(first, "drive_times.csv").Created.Should().Be(2);
        FileReport(first, "routes.csv").Created.Should().Be(1);
        FileReport(first, "route_stops.csv").Created.Should().Be(2);
        FileReport(first, "price_matrix.csv").Created.Should().Be(2);
        FileReport(first, "addons.csv").Created.Should().Be(1);

        // GEL decimals arrive as integer tetri on the public API.
        using var client = CreateClient();
        var route = await client.GetFromJsonAsync<PublicRouteDetailDto>($"/api/v1/routes/juta-trip-{s}");
        route!.Stops.Should().HaveCount(2);
        route.Prices.Single(p => p.VehicleClassCode == "sedan").PriceTetri.Should().Be(35050);
        route.Prices.Single(p => p.VehicleClassCode == "sedan").PriceGel.Should().Be("350.50");
        route.Prices.Single(p => p.VehicleClassCode == "suv4x4").PriceTetri.Should().Be(42000);

        // Running the same import again must change nothing.
        var second = await RunAsync(files);
        second.Applied.Should().BeTrue();
        foreach (var file in second.Files)
        {
            file.Created.Should().Be(0, $"{file.File} should create nothing on re-run");
            file.Updated.Should().Be(0, $"{file.File} should update nothing on re-run");
            file.Deleted.Should().Be(0, $"{file.File} should delete nothing on re-run");
        }
        FileReport(second, "places.csv").Unchanged.Should().Be(2);
        FileReport(second, "route_stops.csv").Unchanged.Should().Be(2);
    }

    [Fact]
    public async Task Import_ShouldUpsertChanges_AndDropStaleStops()
    {
        var s = Suffix();
        await RunAsync(FullSeedSet(s));

        // Same route, higher sedan price, and the stop list shrinks to one entry.
        var update = new ImportFiles(
            Places: null,
            DriveTimes: null,
            Routes: null,
            RouteStops: $"""
            route_slug,order,place_slug,stay_minutes,note_en
            juta-trip-{s},1,juta-{s},300,Longer hike
            """,
            PriceMatrix: $"""
            route_slug,vehicle_class,price_gel
            juta-trip-{s},sedan,360
            juta-trip-{s},suv4x4,420
            """,
            AddOns: null);

        var report = await RunAsync(update);
        report.Applied.Should().BeTrue();
        FileReport(report, "route_stops.csv").Updated.Should().Be(1);
        FileReport(report, "route_stops.csv").Deleted.Should().Be(1);
        FileReport(report, "price_matrix.csv").Updated.Should().Be(1);
        FileReport(report, "price_matrix.csv").Unchanged.Should().Be(1);

        using var client = CreateClient();
        var route = await client.GetFromJsonAsync<PublicRouteDetailDto>($"/api/v1/routes/juta-trip-{s}");
        route!.Stops.Should().HaveCount(1);
        route.Stops[0].StayMinutes.Should().Be(300);
        route.Prices.Single(p => p.VehicleClassCode == "sedan").PriceTetri.Should().Be(36000);
    }

    [Fact]
    public async Task Import_ShouldWriteNothing_WhenAnyFileIsInvalid()
    {
        var s = Suffix();
        var files = FullSeedSet(s) with
        {
            // Unknown departure place: routes.csv becomes invalid.
            Routes = $"""
            slug,title_en,summary_en,type,duration_hours,active_month_from,active_month_to,departure_place_slug,published
            juta-trip-{s},Juta day trip,"Mountain day trip, small groups",day_trip,9.5,5,10,nowhere-{s},1
            """,
        };

        var report = await RunAsync(files);

        report.Applied.Should().BeFalse();
        FileReport(report, "routes.csv").Errors.Should().ContainMatch("*unknown departure place*");
        await using var db = CreateDbContext();
        (await db.Places.AnyAsync(p => p.Slug == $"tbilisi-{s}")).Should()
            .BeFalse("valid files must not be applied while any file has errors");
    }

    [Fact]
    public async Task Import_ShouldReportRowErrors_WithLineNumbers()
    {
        var files = new ImportFiles(
            Places: """
            slug,name_en,region,lat,lng,tags,open_month_from,open_month_to,hours_note,four_wd,description_en,image_files
            Bad Slug,Somewhere,Region,,,,13,,,2,,
            """,
            DriveTimes: null,
            Routes: null,
            RouteStops: null,
            PriceMatrix: """
            route_slug,vehicle_class,price_gel
            missing-route,sedan,350.505
            """,
            AddOns: null);

        var report = await RunAsync(files);

        report.Applied.Should().BeFalse();
        var placeErrors = FileReport(report, "places.csv").Errors;
        placeErrors.Should().ContainMatch("line 2: slug must be*");
        placeErrors.Should().ContainMatch("line 2: open_month_from must be a month*");
        placeErrors.Should().ContainMatch("line 2: four_wd must be 0 or 1");
        FileReport(report, "price_matrix.csv").Errors.Should()
            .ContainMatch("*at most 2 decimal places*");
    }

    [Fact]
    public async Task DryRun_ShouldValidate_WithoutWriting()
    {
        var s = Suffix();
        var report = await RunAsync(FullSeedSet(s), dryRun: true);

        report.Applied.Should().BeFalse();
        report.HasErrors.Should().BeFalse();
        await using var db = CreateDbContext();
        (await db.Places.AnyAsync(p => p.Slug == $"tbilisi-{s}")).Should().BeFalse();
    }

    [Fact]
    public async Task ImportEndpoint_ShouldAcceptMultipart_AndRequireAdmin()
    {
        var s = Suffix();
        using var client = CreateClient();

        using var anonymousForm = SeedForm(s);
        var anonymous = await client.PostAsync("/api/v1/admin/catalog/import", anonymousForm);
        anonymous.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = PostgresApiFactory.AdminEmail,
            password = PostgresApiFactory.AdminPassword,
            turnstileToken = "verified-token",
        });
        var token = (await login.Content.ReadFromJsonAsync<AuthResult>())!.AccessToken;
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);

        using var form = SeedForm(s);
        var response = await client.PostAsync("/api/v1/admin/catalog/import", form);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var report = (await response.Content.ReadFromJsonAsync<ImportReport>())!;
        report.Applied.Should().BeTrue();
        report.Files.Single(f => f.File == "places.csv").Created.Should().Be(2);

        // A file with validation errors is answered as unprocessable, with the report.
        using var badForm = new MultipartFormDataContent
        {
            { new StringContent("code,name_en,price_gel,active\nBAD CODE,Seat,15,1"), "addons", "addons.csv" },
        };
        var bad = await client.PostAsync("/api/v1/admin/catalog/import", badForm);
        bad.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        using var disguisedForm = new MultipartFormDataContent
        {
            { new StringContent("code,name_en,price_gel,active"), "addons", "addons.exe" },
        };
        var disguised = await client.PostAsync("/api/v1/admin/catalog/import", disguisedForm);
        disguised.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using var duplicateForm = new MultipartFormDataContent
        {
            { new StringContent("code,name_en,price_gel,active"), "addons", "addons.csv" },
            { new StringContent("code,name_en,price_gel,active"), "addons", "addons.csv" },
        };
        var duplicate = await client.PostAsync("/api/v1/admin/catalog/import", duplicateForm);
        duplicate.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // -- Helpers -------------------------------------------------------------

    private static string Suffix() => Guid.NewGuid().ToString("n")[..8];

    private static ImportFiles FullSeedSet(string s) => new(
        Places: $"""
        slug,name_en,region,lat,lng,tags,open_month_from,open_month_to,hours_note,four_wd,description_en,image_files
        tbilisi-{s},Tbilisi,Tbilisi,41.72,44.79,city|capital,,,,0,Capital and departure hub,
        juta-{s},Juta,Mtskheta-Mtianeti,42.63,44.72,mountains|hiking,5,10,Snowed in outside summer,1,"Alpine village, trailhead to Chaukhi",
        """,
        DriveTimes: $"""
        from_slug,to_slug,minutes,km
        tbilisi-{s},juta-{s},150,95
        juta-{s},tbilisi-{s},150,95
        """,
        Routes: $"""
        slug,title_en,summary_en,type,duration_hours,active_month_from,active_month_to,departure_place_slug,published
        juta-trip-{s},Juta day trip,"Mountain day trip, small groups",day_trip,9.5,5,10,tbilisi-{s},1
        """,
        RouteStops: $"""
        route_slug,order,place_slug,stay_minutes,note_en
        juta-trip-{s},1,juta-{s},240,Hiking window
        juta-trip-{s},2,tbilisi-{s},0,Drop-off
        """,
        PriceMatrix: $"""
        route_slug,vehicle_class,price_gel
        juta-trip-{s},sedan,350.50
        juta-trip-{s},suv4x4,420
        """,
        AddOns: $"""
        code,name_en,price_gel,active
        child-seat-{s},Child seat,15,1
        """);

    private static MultipartFormDataContent SeedForm(string s)
    {
        var files = FullSeedSet(s);
        return new MultipartFormDataContent
        {
            { new StringContent(files.Places!), "places", "places.csv" },
            { new StringContent(files.DriveTimes!), "drive_times", "drive_times.csv" },
            { new StringContent(files.Routes!), "routes", "routes.csv" },
            { new StringContent(files.RouteStops!), "route_stops", "route_stops.csv" },
            { new StringContent(files.PriceMatrix!), "price_matrix", "price_matrix.csv" },
            { new StringContent(files.AddOns!), "addons", "addons.csv" },
        };
    }

    private async Task<ImportReport> RunAsync(ImportFiles files, bool dryRun = false)
    {
        using var scope = factory.Services.CreateScope();
        var importer = scope.ServiceProvider.GetRequiredService<CatalogImporter>();
        return await importer.ImportAsync(files, dryRun, CancellationToken.None);
    }

    private static ImportFileReport FileReport(ImportReport report, string file) =>
        report.Files.Single(f => f.File == file);

    private Api.Infrastructure.AppDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<Api.Infrastructure.AppDbContext>()
            .UseNpgsql(factory.ConnectionString)
            .Options;
        return new Api.Infrastructure.AppDbContext(options);
    }

    private HttpClient CreateClient() => factory.CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        HandleCookies = false,
    });
}
