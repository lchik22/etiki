using Api.Domain;
using Api.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Testcontainers.PostgreSql;

namespace Api.Tests;

public sealed class ActiveDriverPhotoMigrationTests : IAsyncLifetime
{
    private const string PreviousMigration = "20260713133503_EnforceDriverScheduleAvailability";
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:16").Build();

    public Task InitializeAsync() => _postgres.StartAsync();

    public Task DisposeAsync() => _postgres.DisposeAsync().AsTask();

    [Fact]
    public async Task Migration_ShouldSuspendExistingActiveDriver_WhenPhotoIsMissing()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(_postgres.GetConnectionString())
            .Options;
        await using var db = new AppDbContext(options);
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration);

        await db.Database.OpenConnectionAsync();
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = """
            INSERT INTO "Drivers"
                ("DisplayName", "Languages", "Status", "CreatedAtUtc", "UpdatedAtUtc")
            VALUES
                ('Migration Photo Driver', ARRAY[]::text[], 'Active', CURRENT_TIMESTAMP, CURRENT_TIMESTAMP)
            RETURNING "Id";
            """;
        var driverId = (long)(await command.ExecuteScalarAsync())!;

        await migrator.MigrateAsync();
        db.ChangeTracker.Clear();

        var migrated = await db.Drivers.SingleAsync(row => row.Id == driverId);
        migrated.Status.Should().Be(DriverStatus.Suspended);
        migrated.Photo.Should().BeNull();
    }
}
