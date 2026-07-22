using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Api.Domain;
using Api.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Api.Tests;

[Collection(PostgresCollection.Name)]
public class AdminDriverEndpointsTests(PostgresApiFactory factory)
{
    private record AuthUser(long Id, string Email, string[] Roles);

    private record AuthResult(string AccessToken, DateTime ExpiresAtUtc, AuthUser User);

    private record ChecklistDto(
        bool ProfilePhoto,
        bool IdentityDocument,
        bool DrivingLicence,
        bool VehicleRegistration,
        bool VehicleInsurance,
        bool VehiclePhotos,
        bool InterviewDone,
        bool AgreementSigned,
        bool PriceMatrixSignedOff,
        bool AllPassed);

    private record VehicleDto(long Id, long VehicleClassId, string VehicleClassCode, string Plate);

    private record DocumentDto(
        long Id, string Type, string Status, string? ReviewedByEmail, DateTime? ReviewedAtUtc);

    private record DriverDetailDto(
        long Id,
        string DisplayName,
        string? Photo,
        string Status,
        long? UserId,
        string? UserEmail,
        string? UserPhone,
        bool TelegramLinked,
        List<VehicleDto> Vehicles,
        List<DocumentDto> Documents,
        ChecklistDto Checklist);

    private record PublicDriverDto(long Id, string DisplayName);

    private static readonly string[] AllDocumentTypes =
    [
        "identity_document", "driving_licence", "vehicle_registration",
        "vehicle_insurance", "vehicle_photo", "agreement",
    ];

    [Fact]
    public async Task CreateDriver_ShouldStartApplied_WithEmptyChecklist()
    {
        using var client = await CreateAdminClientAsync();
        var driver = await CreateDriverAsync(client, "Checklist Driver");

        driver.Status.Should().Be("applied");
        driver.Checklist.AllPassed.Should().BeFalse();
        driver.Checklist.ProfilePhoto.Should().BeFalse();
        driver.Checklist.IdentityDocument.Should().BeFalse();
        driver.Documents.Should().BeEmpty();
        driver.Vehicles.Should().BeEmpty();
    }

    [Fact]
    public async Task Activation_ShouldBeRefused_UntilChecklistComplete()
    {
        using var client = await CreateAdminClientAsync();
        var driver = await CreateDriverAsync(client, "Incomplete Driver");

        var toVetting = await client.PostAsJsonAsync(
            $"/api/v1/admin/drivers/{driver.Id}/status", new { status = "vetting" });
        toVetting.StatusCode.Should().Be(HttpStatusCode.OK);

        var toActive = await client.PostAsJsonAsync(
            $"/api/v1/admin/drivers/{driver.Id}/status", new { status = "active" });
        toActive.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await toActive.Content.ReadAsStringAsync()).Should().Contain("identity document");
    }

    [Fact]
    public async Task IllegalTransition_ShouldBeRefused()
    {
        using var client = await CreateAdminClientAsync();
        var driver = await CreateDriverAsync(client, "Jumping Driver");

        // Straight from applied to active skips vetting entirely.
        var response = await client.PostAsJsonAsync(
            $"/api/v1/admin/drivers/{driver.Id}/status", new { status = "active" });
        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task FullVettingFlow_ShouldActivateDriver_AndPublishPublicly()
    {
        using var client = await CreateAdminClientAsync();
        var driver = await CreateDriverAsync(
            client,
            $"Vetted Driver {Guid.NewGuid():n}"[..30],
            "drivers/vetted-driver.webp");

        var addVehicle = await client.PostAsJsonAsync($"/api/v1/admin/drivers/{driver.Id}/vehicles", new
        {
            vehicleClassId = 1,
            make = "Toyota",
            model = "Prius",
            year = 2020,
            plate = "AA-001-BB",
            seats = 4,
            photos = Array.Empty<string>(),
        });
        addVehicle.StatusCode.Should().Be(HttpStatusCode.OK);

        await CompleteVettingChecklistAsync(client, driver.Id);

        var detail = await GetDriverAsync(client, driver.Id);
        detail.Checklist.AllPassed.Should().BeTrue();
        detail.Checklist.ProfilePhoto.Should().BeTrue();
        detail.Documents.Should().OnlyContain(d => d.Status == "approved");
        detail.Documents.Should().OnlyContain(d => d.ReviewedByEmail == PostgresApiFactory.AdminEmail);

        (await client.PostAsJsonAsync($"/api/v1/admin/drivers/{driver.Id}/status", new { status = "vetting" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var activate = await client.PostAsJsonAsync(
            $"/api/v1/admin/drivers/{driver.Id}/status", new { status = "active" });
        activate.StatusCode.Should().Be(HttpStatusCode.OK);
        (await activate.Content.ReadFromJsonAsync<DriverDetailDto>())!.Status.Should().Be("active");

        // An active driver appears on the public directory.
        var publicDrivers = await client.GetFromJsonAsync<List<PublicDriverDto>>("/api/v1/drivers");
        publicDrivers.Should().Contain(d => d.Id == driver.Id);

        // Suspension takes them straight back off it.
        (await client.PostAsJsonAsync($"/api/v1/admin/drivers/{driver.Id}/status", new { status = "suspended" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        publicDrivers = await client.GetFromJsonAsync<List<PublicDriverDto>>("/api/v1/drivers");
        publicDrivers.Should().NotContain(d => d.Id == driver.Id);
    }

    [Fact]
    public async Task Activation_ShouldRequireProfilePhoto_AfterOtherChecksPass()
    {
        using var client = await CreateAdminClientAsync();
        var driver = await CreateDriverAsync(client, "Photo Checklist Driver");
        await CompleteVettingChecklistAsync(client, driver.Id);

        var detail = await GetDriverAsync(client, driver.Id);
        detail.Checklist.ProfilePhoto.Should().BeFalse();
        detail.Checklist.AllPassed.Should().BeFalse();

        (await client.PostAsJsonAsync(
            $"/api/v1/admin/drivers/{driver.Id}/status", new { status = "vetting" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        var rejected = await client.PostAsJsonAsync(
            $"/api/v1/admin/drivers/{driver.Id}/status", new { status = "active" });
        rejected.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await rejected.Content.ReadAsStringAsync()).Should().Contain("profile photo");

        var addPhoto = await client.PutAsJsonAsync($"/api/v1/admin/drivers/{driver.Id}", new
        {
            displayName = driver.DisplayName,
            bioEn = (string?)null,
            languages = new[] { "ka", "en" },
            photo = "drivers/checklist-driver.webp",
            commissionPctOverride = (decimal?)null,
        });
        addPhoto.StatusCode.Should().Be(HttpStatusCode.OK);
        (await addPhoto.Content.ReadFromJsonAsync<DriverDetailDto>())!
            .Checklist.AllPassed.Should().BeTrue();

        (await client.PostAsJsonAsync(
            $"/api/v1/admin/drivers/{driver.Id}/status", new { status = "active" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Update_ShouldRefuseRemovingPhoto_FromActiveDriver()
    {
        using var client = await CreateAdminClientAsync();
        var driver = await CreateDriverAsync(
            client, "Active Photo Driver", "drivers/active-photo-driver.webp");
        await CompleteVettingChecklistAsync(client, driver.Id);
        (await client.PostAsJsonAsync(
            $"/api/v1/admin/drivers/{driver.Id}/status", new { status = "vetting" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.PostAsJsonAsync(
            $"/api/v1/admin/drivers/{driver.Id}/status", new { status = "active" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var response = await client.PutAsJsonAsync($"/api/v1/admin/drivers/{driver.Id}", new
        {
            displayName = driver.DisplayName,
            bioEn = (string?)null,
            languages = new[] { "ka", "en" },
            photo = (string?)null,
            commissionPctOverride = (decimal?)null,
        });

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await response.Content.ReadAsStringAsync()).Should().Contain("requires a profile photo");
        var unchanged = await GetDriverAsync(client, driver.Id);
        unchanged.Status.Should().Be("active");
        unchanged.Photo.Should().Be("drivers/active-photo-driver.webp");
    }

    [Fact]
    public async Task ActivePhotoConstraint_ShouldRejectDirectWrite()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Drivers.Add(new Driver
        {
            DisplayName = "Constraint Photo Driver",
            Photo = "\t",
            Status = DriverStatus.Active,
        });

        var action = () => db.SaveChangesAsync();

        var exception = await action.Should().ThrowAsync<DbUpdateException>();
        exception.Which.InnerException.Should().BeOfType<PostgresException>()
            .Which.ConstraintName.Should().Be(Driver.ActivePhotoConstraintName);
    }

    [Fact]
    public async Task RejectedDocument_ShouldNotSatisfyChecklist()
    {
        using var client = await CreateAdminClientAsync();
        var driver = await CreateDriverAsync(client, "Rejected Docs Driver");

        await client.PostAsJsonAsync($"/api/v1/admin/drivers/{driver.Id}/documents", new
        {
            type = "identity_document",
            fileKey = $"driver-docs/{Guid.NewGuid():n}.pdf",
        });
        var detail = await GetDriverAsync(client, driver.Id);
        var documentId = detail.Documents.Single().Id;

        await client.PostAsJsonAsync(
            $"/api/v1/admin/drivers/{driver.Id}/documents/{documentId}/review",
            new { status = "rejected" });

        detail = await GetDriverAsync(client, driver.Id);
        detail.Checklist.IdentityDocument.Should().BeFalse();
        detail.Documents.Single().Status.Should().Be("rejected");
    }

    [Fact]
    public async Task VehicleLifecycle_ShouldSupportUpdateAndDelete()
    {
        using var client = await CreateAdminClientAsync();
        var driver = await CreateDriverAsync(client, "Vehicle Driver");

        await client.PostAsJsonAsync($"/api/v1/admin/drivers/{driver.Id}/vehicles", new
        {
            vehicleClassId = 1,
            make = "Toyota",
            model = "Camry",
            year = 2019,
            plate = "BB-002-CC",
            seats = 4,
            photos = Array.Empty<string>(),
        });
        var detail = await GetDriverAsync(client, driver.Id);
        var vehicleId = detail.Vehicles.Single().Id;

        var update = await client.PutAsJsonAsync(
            $"/api/v1/admin/drivers/{driver.Id}/vehicles/{vehicleId}", new
            {
                vehicleClassId = 3,
                make = "Toyota",
                model = "Land Cruiser",
                year = 2021,
                plate = "BB-002-CC",
                seats = 4,
                photos = Array.Empty<string>(),
            });
        update.StatusCode.Should().Be(HttpStatusCode.OK);
        detail = (await update.Content.ReadFromJsonAsync<DriverDetailDto>())!;
        detail.Vehicles.Single().VehicleClassCode.Should().Be("suv4x4");

        var delete = await client.DeleteAsync($"/api/v1/admin/drivers/{driver.Id}/vehicles/{vehicleId}");
        delete.StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await GetDriverAsync(client, driver.Id)).Vehicles.Should().BeEmpty();
    }

    // -- Helpers -------------------------------------------------------------

    private async Task<HttpClient> CreateAdminClientAsync()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new
        {
            email = PostgresApiFactory.AdminEmail,
            password = PostgresApiFactory.AdminPassword,
            turnstileToken = "verified-token",
        });
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var auth = (await login.Content.ReadFromJsonAsync<AuthResult>())!;
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return client;
    }

    private static async Task CompleteVettingChecklistAsync(HttpClient client, long driverId)
    {
        foreach (var type in AllDocumentTypes)
        {
            var addDocument = await client.PostAsJsonAsync($"/api/v1/admin/drivers/{driverId}/documents", new
            {
                type,
                fileKey = $"driver-docs/{Guid.NewGuid():n}.pdf",
            });
            addDocument.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var detail = await GetDriverAsync(client, driverId);
        foreach (var document in detail.Documents)
        {
            var review = await client.PostAsJsonAsync(
                $"/api/v1/admin/drivers/{driverId}/documents/{document.Id}/review",
                new { status = "approved" });
            review.StatusCode.Should().Be(HttpStatusCode.OK);
        }

        var setChecks = await client.PutAsJsonAsync($"/api/v1/admin/drivers/{driverId}/checks", new
        {
            interviewDone = true,
            priceMatrixSignedOff = true,
        });
        setChecks.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static async Task<DriverDetailDto> CreateDriverAsync(
        HttpClient client,
        string displayName,
        string? photo = null)
    {
        var response = await client.PostAsJsonAsync("/api/v1/admin/drivers", new
        {
            displayName,
            bioEn = "Experienced mountain-road driver.",
            languages = new[] { "ka", "en" },
            photo,
            commissionPctOverride = (decimal?)null,
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<DriverDetailDto>())!;
    }

    private static async Task<DriverDetailDto> GetDriverAsync(HttpClient client, long id)
    {
        var response = await client.GetAsync($"/api/v1/admin/drivers/{id}");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<DriverDetailDto>())!;
    }

    private const string DriverPassword = "Dr1ver#Integration1";

    private async Task<string> RegisterAccountAsync(bool verified = true, string? role = null)
    {
        var email = $"driver-link-{Guid.NewGuid():n}@example.test";
        await using var scope = factory.Services.CreateAsyncScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var user = new AppUser { UserName = email, Email = email, EmailConfirmed = verified };
        (await userManager.CreateAsync(user, DriverPassword)).Succeeded.Should().BeTrue();
        (await userManager.AddToRoleAsync(user, role ?? RoleNames.Traveler)).Succeeded.Should().BeTrue();
        return email;
    }

    private async Task<HttpClient> SignInAsync(string email)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            HandleCookies = false,
        });
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = DriverPassword, turnstileToken = "verified-token" });
        login.StatusCode.Should().Be(HttpStatusCode.OK);
        var auth = (await login.Content.ReadFromJsonAsync<AuthResult>())!;
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", auth.AccessToken);
        return client;
    }

    private static Task<HttpResponseMessage> LinkAccountAsync(
        HttpClient client, long driverId, string email, string phone = "+995 555 000 001") =>
        client.PostAsJsonAsync($"/api/v1/admin/drivers/{driverId}/account", new { email, phone });

    [Fact]
    public async Task LinkAccount_ShouldGrantDriverRoleAndPhone_WhenAccountIsVerified()
    {
        using var client = await CreateAdminClientAsync();
        var driver = await CreateDriverAsync(client, "Linkable Driver");
        var email = await RegisterAccountAsync();

        var response = await LinkAccountAsync(client, driver.Id, email, "+995 555 123 456");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var detail = (await response.Content.ReadFromJsonAsync<DriverDetailDto>())!;
        detail.UserEmail.Should().Be(email);
        detail.UserPhone.Should().Be("+995 555 123 456");
        detail.UserId.Should().NotBeNull();

        using var driverClient = await SignInAsync(email);
        var me = await driverClient.GetAsync("/api/v1/auth/me");
        var identity = (await me.Content.ReadFromJsonAsync<AuthUser>())!;
        identity.Roles.Should().Contain(RoleNames.Driver);
    }

    [Fact]
    public async Task LinkAccount_ShouldOpenConsoleAndTelegramLinking_ForTheDriver()
    {
        using var client = await CreateAdminClientAsync();
        var driver = await CreateDriverAsync(client, "Dispatchable Driver");
        var email = await RegisterAccountAsync();
        (await LinkAccountAsync(client, driver.Id, email)).StatusCode.Should().Be(HttpStatusCode.OK);

        using var driverClient = await SignInAsync(email);

        // The dispatch loop needs both of these: the console to work the trip,
        // and a link code to bind the Telegram chat that receives the card.
        var profile = await driverClient.GetAsync("/api/v1/driver/profile");
        profile.StatusCode.Should().Be(HttpStatusCode.OK);
        var trips = await driverClient.GetAsync("/api/v1/driver/trips");
        trips.StatusCode.Should().Be(HttpStatusCode.OK);
        var link = await driverClient.PostAsync("/api/v1/driver/telegram-link", content: null);
        link.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task LinkAccount_ShouldReject_WhenAccountEmailIsUnverified()
    {
        using var client = await CreateAdminClientAsync();
        var driver = await CreateDriverAsync(client, "Unverified Link");
        var email = await RegisterAccountAsync(verified: false);

        var response = await LinkAccountAsync(client, driver.Id, email);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var detail = await GetDriverAsync(client, driver.Id);
        detail.UserId.Should().BeNull();
    }

    [Fact]
    public async Task LinkAccount_ShouldReject_WhenAccountBelongsToAnotherDriver()
    {
        using var client = await CreateAdminClientAsync();
        var first = await CreateDriverAsync(client, "First Claimant");
        var second = await CreateDriverAsync(client, "Second Claimant");
        var email = await RegisterAccountAsync();
        (await LinkAccountAsync(client, first.Id, email)).StatusCode.Should().Be(HttpStatusCode.OK);

        var response = await LinkAccountAsync(client, second.Id, email);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await GetDriverAsync(client, second.Id)).UserId.Should().BeNull();
    }

    [Fact]
    public async Task LinkAccount_ShouldReject_WhenAccountIsAdministrator()
    {
        using var client = await CreateAdminClientAsync();
        var driver = await CreateDriverAsync(client, "Admin Link");

        var response = await LinkAccountAsync(client, driver.Id, PostgresApiFactory.AdminEmail);

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await GetDriverAsync(client, driver.Id)).UserId.Should().BeNull();
    }

    [Fact]
    public async Task LinkAccount_ShouldReject_WhenNoAccountIsRegistered()
    {
        using var client = await CreateAdminClientAsync();
        var driver = await CreateDriverAsync(client, "Missing Account");

        var response = await LinkAccountAsync(client, driver.Id, "nobody@example.test");

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await GetDriverAsync(client, driver.Id)).UserId.Should().BeNull();
    }

    [Fact]
    public async Task UnlinkAccount_ShouldRevokeRoleAndClearTelegramChat()
    {
        using var client = await CreateAdminClientAsync();
        var driver = await CreateDriverAsync(client, "Unlinkable Driver");
        var email = await RegisterAccountAsync();
        (await LinkAccountAsync(client, driver.Id, email)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await GetDriverAsync(client, driver.Id)).TelegramLinked.Should().BeFalse();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Drivers.SingleAsync(d => d.Id == driver.Id);
            row.TelegramChatId = Random.Shared.NextInt64(1_000_000, long.MaxValue);
            await db.SaveChangesAsync();
        }

        (await GetDriverAsync(client, driver.Id)).TelegramLinked.Should().BeTrue();

        var response = await client.DeleteAsync($"/api/v1/admin/drivers/{driver.Id}/account");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var detail = (await response.Content.ReadFromJsonAsync<DriverDetailDto>())!;
        detail.UserId.Should().BeNull();
        detail.TelegramLinked.Should().BeFalse();

        await using var check = factory.Services.CreateAsyncScope();
        var context = check.ServiceProvider.GetRequiredService<AppDbContext>();
        var unlinked = await context.Drivers.AsNoTracking().SingleAsync(d => d.Id == driver.Id);
        unlinked.TelegramChatId.Should().BeNull();

        using var driverClient = await SignInAsync(email);
        var trips = await driverClient.GetAsync("/api/v1/driver/trips");
        trips.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Offboard_ShouldBeTerminal_AndRevokeDriverAccess()
    {
        using var client = await CreateAdminClientAsync();
        var driver = await CreateDriverAsync(client, "Departing Driver");
        var email = await RegisterAccountAsync();
        (await LinkAccountAsync(client, driver.Id, email)).StatusCode.Should().Be(HttpStatusCode.OK);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Drivers.SingleAsync(item => item.Id == driver.Id);
            row.TelegramChatId = Random.Shared.NextInt64(1_000_000, long.MaxValue);
            await db.SaveChangesAsync();
        }

        var response = await client.PostAsJsonAsync(
            $"/api/v1/admin/drivers/{driver.Id}/status",
            new { status = "offboarded" });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var detail = (await response.Content.ReadFromJsonAsync<DriverDetailDto>())!;
        detail.Status.Should().Be("offboarded");
        detail.UserId.Should().BeNull();
        detail.TelegramLinked.Should().BeFalse();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var row = await db.Drivers.AsNoTracking().SingleAsync(item => item.Id == driver.Id);
            row.OffboardedAtUtc.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
        }

        var reverse = await client.PostAsJsonAsync(
            $"/api/v1/admin/drivers/{driver.Id}/status",
            new { status = "vetting" });
        reverse.StatusCode.Should().Be(HttpStatusCode.Conflict);

        using var formerDriverClient = await SignInAsync(email);
        var me = await formerDriverClient.GetFromJsonAsync<AuthUser>("/api/v1/auth/me");
        me!.Roles.Should().NotContain(RoleNames.Driver);
        (await formerDriverClient.GetAsync("/api/v1/driver/trips"))
            .StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
