using System.Text.Json;
using Api.Domain;
using Api.Infrastructure;
using Api.Infrastructure.Auditing;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Api.Tests;

[Collection(PostgresCollection.Name)]
public class AuditInterceptorTests(PostgresApiFactory factory)
{
    private long _actorId;

    private sealed class StubActor(long id) : ICurrentActor
    {
        public long? UserId => id;
    }

    private async Task<AppDbContext> CreateContextAsync()
    {
        // The audit trail references a real user; booting the host to create one
        // also applies the migration chain before direct database access.
        _actorId = await EnsureActorUserAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(factory.ConnectionString)
            .AddInterceptors(new AuditSaveChangesInterceptor(new StubActor(_actorId)))
            .Options;
        return new AppDbContext(options);
    }

    private async Task<long> EnsureActorUserAsync()
    {
        const string email = "audit-actor@example.test";
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var existing = await userManager.FindByEmailAsync(email);
        if (existing is not null)
        {
            return existing.Id;
        }

        var user = new AppUser { UserName = email, Email = email, EmailConfirmed = true };
        (await userManager.CreateAsync(user, "Audit#Actor1")).Succeeded.Should().BeTrue();
        return user.Id;
    }

    private static string UniqueSlug(string prefix) => $"{prefix}-{Guid.NewGuid():n}";

    [Fact]
    public async Task Create_ShouldWriteCreatedEntry_WithValuesAndActor()
    {
        await using var db = await CreateContextAsync();
        var place = new Place { Slug = UniqueSlug("audit-create"), NameEn = "Audit Town", Region = "Test" };
        db.Places.Add(place);
        await db.SaveChangesAsync();

        var entry = await SingleEntryAsync(db, nameof(Place), place.Id);
        entry.Action.Should().Be(AuditAction.Created);
        entry.AdminUserId.Should().Be(_actorId);

        var values = ValuesOf(entry);
        values.GetProperty("nameEn").GetString().Should().Be("Audit Town");
        // Bookkeeping timestamps are excluded from every diff.
        values.TryGetProperty("createdAtUtc", out _).Should().BeFalse();
        values.TryGetProperty("updatedAtUtc", out _).Should().BeFalse();
    }

    [Fact]
    public async Task Update_ShouldWriteUpdatedEntry_WithFromAndTo()
    {
        await using var db = await CreateContextAsync();
        var addOn = new AddOn { Code = UniqueSlug("audit-upd"), NameEn = "Child seat", PriceTetri = 1000, Active = true };
        db.AddOns.Add(addOn);
        await db.SaveChangesAsync();

        addOn.PriceTetri = 2000;
        addOn.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();

        var entries = await EntriesAsync(db, nameof(AddOn), addOn.Id);
        entries.Should().HaveCount(2);
        var updated = entries.Single(e => e.Action == AuditAction.Updated);

        var changes = ChangesOf(updated);
        changes.GetProperty("priceTetri").GetProperty("from").GetInt32().Should().Be(1000);
        changes.GetProperty("priceTetri").GetProperty("to").GetInt32().Should().Be(2000);
        changes.TryGetProperty("updatedAtUtc", out _).Should().BeFalse();
    }

    [Fact]
    public async Task Update_ShouldWriteNothing_WhenOnlyExcludedFieldsChange()
    {
        await using var db = await CreateContextAsync();
        var place = new Place { Slug = UniqueSlug("audit-noop"), NameEn = "Noop", Region = "Test" };
        db.Places.Add(place);
        await db.SaveChangesAsync();

        place.UpdatedAtUtc = DateTime.UtcNow.AddMinutes(1);
        await db.SaveChangesAsync();

        var entries = await EntriesAsync(db, nameof(Place), place.Id);
        entries.Should().ContainSingle(e => e.Action == AuditAction.Created);
    }

    [Fact]
    public async Task Delete_ShouldWriteDeletedEntry_WithFinalValues()
    {
        await using var db = await CreateContextAsync();
        var addOn = new AddOn { Code = UniqueSlug("audit-del"), NameEn = "Wifi", PriceTetri = 500, Active = true };
        db.AddOns.Add(addOn);
        await db.SaveChangesAsync();

        db.AddOns.Remove(addOn);
        await db.SaveChangesAsync();

        var entries = await EntriesAsync(db, nameof(AddOn), addOn.Id);
        var deleted = entries.Single(e => e.Action == AuditAction.Deleted);
        ValuesOf(deleted).GetProperty("nameEn").GetString().Should().Be("Wifi");
    }

    [Fact]
    public async Task ContactFieldChange_ShouldAppearMasked_InDiff()
    {
        await using var db = await CreateContextAsync();
        var application = new DriverApplication
        {
            Name = "Test Applicant",
            Phone = "+995000000000",
            Email = "applicant@example.test",
            City = "Tbilisi",
            VehicleDesc = "Sedan",
            Languages = "ka,en",
        };
        db.DriverApplications.Add(application);
        await db.SaveChangesAsync();

        application.Phone = "+995111111111";
        application.UpdatedAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();

        var entries = await EntriesAsync(db, nameof(DriverApplication), application.Id);

        // The created snapshot must not carry the applicant's contact details.
        var createdValues = ValuesOf(entries.Single(e => e.Action == AuditAction.Created));
        createdValues.GetProperty("phone").GetString().Should().Be(AuditPolicy.Mask);
        createdValues.GetProperty("email").GetString().Should().Be(AuditPolicy.Mask);
        createdValues.GetProperty("name").GetString().Should().Be(AuditPolicy.Mask);
        createdValues.GetProperty("city").GetString().Should().Be("Tbilisi");

        // The update shows that the phone changed, never what it was or became.
        var changes = ChangesOf(entries.Single(e => e.Action == AuditAction.Updated));
        changes.GetProperty("phone").GetProperty("from").GetString().Should().Be(AuditPolicy.Mask);
        changes.GetProperty("phone").GetProperty("to").GetString().Should().Be(AuditPolicy.Mask);
        entries.Should().OnlyContain(e => !e.DiffJson.Contains("+995"));
    }

    [Fact]
    public async Task DocumentStorageKey_ShouldNeverAppear_InDiff()
    {
        await using var db = await CreateContextAsync();
        var driver = new Driver { DisplayName = "Audit Driver", Status = DriverStatus.Vetting };
        db.Drivers.Add(driver);
        await db.SaveChangesAsync();

        var document = new DriverDocument
        {
            DriverId = driver.Id,
            Type = DriverDocumentType.DrivingLicence,
            FileKey = "driver-docs/secret-object-key.pdf",
        };
        db.DriverDocuments.Add(document);
        await db.SaveChangesAsync();

        var entry = await SingleEntryAsync(db, nameof(DriverDocument), document.Id);
        ValuesOf(entry).GetProperty("fileKey").GetString().Should().Be(AuditPolicy.Mask);
        entry.DiffJson.Should().NotContain("secret-object-key");
    }

    [Fact]
    public async Task NonAllowlistedEntity_ShouldNotBeAudited()
    {
        await using var db = await CreateContextAsync();
        var log = new EmailLog
        {
            To = "someone@example.test",
            Template = "test",
            Status = EmailSendStatus.Sent,
            AtUtc = DateTime.UtcNow,
        };
        db.EmailLogs.Add(log);
        await db.SaveChangesAsync();

        var entries = await db.AuditLog.Where(e => e.Entity == nameof(EmailLog)).ToListAsync();
        entries.Should().BeEmpty();
    }

    private static async Task<AuditLogEntry> SingleEntryAsync(AppDbContext db, string entity, long entityId) =>
        (await EntriesAsync(db, entity, entityId)).Should().ContainSingle().Subject;

    private static Task<List<AuditLogEntry>> EntriesAsync(AppDbContext db, string entity, long entityId) =>
        db.AuditLog.AsNoTracking()
            .Where(e => e.Entity == entity && e.EntityId == entityId)
            .OrderBy(e => e.Id)
            .ToListAsync();

    private static JsonElement ValuesOf(AuditLogEntry entry) =>
        JsonDocument.Parse(entry.DiffJson).RootElement.GetProperty("values");

    private static JsonElement ChangesOf(AuditLogEntry entry) =>
        JsonDocument.Parse(entry.DiffJson).RootElement.GetProperty("changes");
}
