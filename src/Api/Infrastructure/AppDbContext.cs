using Api.Domain;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Api.Infrastructure;

public class AppDbContext(DbContextOptions<AppDbContext> options)
    : IdentityDbContext<AppUser, AppRole, long>(options), IDataProtectionKeyContext
{
    public DbSet<SystemInfo> SystemInfo => Set<SystemInfo>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<EmailLog> EmailLogs => Set<EmailLog>();

    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    public DbSet<Place> Places => Set<Place>();

    public DbSet<PlaceDriveTime> PlaceDriveTimes => Set<PlaceDriveTime>();

    public DbSet<RouteProduct> RouteProducts => Set<RouteProduct>();

    public DbSet<RouteStop> RouteStops => Set<RouteStop>();

    public DbSet<VehicleClass> VehicleClasses => Set<VehicleClass>();

    public DbSet<AddOn> AddOns => Set<AddOn>();

    public DbSet<PriceMatrixEntry> PriceMatrixEntries => Set<PriceMatrixEntry>();

    public DbSet<Driver> Drivers => Set<Driver>();

    public DbSet<Vehicle> Vehicles => Set<Vehicle>();

    public DbSet<DriverDocument> DriverDocuments => Set<DriverDocument>();

    public DbSet<DriverApplication> DriverApplications => Set<DriverApplication>();

    public DbSet<DriverAvailabilityBlock> DriverAvailabilityBlocks => Set<DriverAvailabilityBlock>();

    public DbSet<AuditLogEntry> AuditLog => Set<AuditLogEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<SystemInfo>(entity =>
        {
            entity.Property(x => x.Key).HasMaxLength(128);
            entity.Property(x => x.Value).HasMaxLength(1024);
            entity.HasIndex(x => x.Key).IsUnique();
        });

        modelBuilder.Entity<RefreshToken>(entity =>
        {
            // SHA-256 as lowercase hex.
            entity.Property(x => x.TokenHash).HasMaxLength(64);
            entity.HasIndex(x => x.TokenHash).IsUnique();
            // Reuse detection revokes a whole family at once.
            entity.HasIndex(x => x.FamilyId);
            entity.HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EmailLog>(entity =>
        {
            // 320 is the maximum length of an email address (64 local + @ + 255 domain).
            entity.Property(x => x.To).HasMaxLength(320);
            entity.Property(x => x.Template).HasMaxLength(128);
            entity.Property(x => x.ProviderRef).HasMaxLength(256);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
        });

        ConfigureCatalog(modelBuilder);

        modelBuilder.Entity<AuditLogEntry>(entity =>
        {
            entity.Property(x => x.Action).HasConversion<string>().HasMaxLength(16);
            entity.Property(x => x.Entity).HasMaxLength(64);
            entity.Property(x => x.DiffJson).HasColumnType("jsonb");
            // The trail is queried per record ("who touched this route") and per
            // period (the audit list page); both need an index to stay cheap.
            entity.HasIndex(x => new { x.Entity, x.EntityId });
            entity.HasIndex(x => x.AtUtc);
            // Audit history outlives the admin account that produced it.
            entity.HasOne(x => x.AdminUser)
                .WithMany()
                .HasForeignKey(x => x.AdminUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });
    }

    private static void ConfigureCatalog(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Place>(entity =>
        {
            entity.Property(x => x.Slug).HasMaxLength(128);
            entity.HasIndex(x => x.Slug).IsUnique();
            entity.Property(x => x.NameEn).HasMaxLength(256);
            entity.Property(x => x.Region).HasMaxLength(128);
            entity.Property(x => x.HoursNote).HasMaxLength(512);
        });

        modelBuilder.Entity<PlaceDriveTime>(entity =>
        {
            entity.HasIndex(x => new { x.FromPlaceId, x.ToPlaceId }).IsUnique();
            entity.ToTable(t => t.HasCheckConstraint(
                "CK_PlaceDriveTimes_DistinctPlaces", "\"FromPlaceId\" <> \"ToPlaceId\""));
            entity.HasOne(x => x.FromPlace)
                .WithMany()
                .HasForeignKey(x => x.FromPlaceId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.ToPlace)
                .WithMany()
                .HasForeignKey(x => x.ToPlaceId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RouteProduct>(entity =>
        {
            entity.Property(x => x.Slug).HasMaxLength(128);
            entity.HasIndex(x => x.Slug).IsUnique();
            entity.Property(x => x.TitleEn).HasMaxLength(256);
            entity.Property(x => x.SummaryEn).HasMaxLength(2048);
            entity.Property(x => x.Type).HasConversion<string>().HasMaxLength(16);
            entity.Property(x => x.DurationHours).HasPrecision(4, 1);
            // A departure place referenced by routes cannot be deleted.
            entity.HasOne(x => x.DeparturePlace)
                .WithMany()
                .HasForeignKey(x => x.DeparturePlaceId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<RouteStop>(entity =>
        {
            entity.HasIndex(x => new { x.RouteProductId, x.Order }).IsUnique();
            entity.Property(x => x.NoteEn).HasMaxLength(512);
            entity.HasOne(x => x.RouteProduct)
                .WithMany(x => x.Stops)
                .HasForeignKey(x => x.RouteProductId)
                .OnDelete(DeleteBehavior.Cascade);
            // A place referenced by route stops cannot be deleted.
            entity.HasOne(x => x.Place)
                .WithMany()
                .HasForeignKey(x => x.PlaceId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<VehicleClass>(entity =>
        {
            entity.Property(x => x.Code).HasMaxLength(32);
            entity.HasIndex(x => x.Code).IsUnique();
            entity.Property(x => x.NameEn).HasMaxLength(128);
            entity.HasData(
                new VehicleClass { Id = 1, Code = "sedan", NameEn = "Sedan", MinPax = 1, MaxPax = 3 },
                new VehicleClass { Id = 2, Code = "minivan", NameEn = "Minivan", MinPax = 4, MaxPax = 6 },
                new VehicleClass { Id = 3, Code = "suv4x4", NameEn = "4x4 SUV", MinPax = 1, MaxPax = 4 });
        });

        modelBuilder.Entity<AddOn>(entity =>
        {
            entity.Property(x => x.Code).HasMaxLength(64);
            entity.HasIndex(x => x.Code).IsUnique();
            entity.Property(x => x.NameEn).HasMaxLength(256);
        });

        modelBuilder.Entity<PriceMatrixEntry>(entity =>
        {
            entity.HasIndex(x => new { x.RouteProductId, x.VehicleClassId }).IsUnique();
            entity.HasOne(x => x.RouteProduct)
                .WithMany(x => x.Prices)
                .HasForeignKey(x => x.RouteProductId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.VehicleClass)
                .WithMany()
                .HasForeignKey(x => x.VehicleClassId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Driver>(entity =>
        {
            // One driver record per account; multiple unlinked records may coexist.
            entity.HasIndex(x => x.UserId).IsUnique();
            entity.Property(x => x.DisplayName).HasMaxLength(128);
            entity.Property(x => x.Photo).HasMaxLength(256);
            entity.Property(x => x.CommissionPctOverride).HasPrecision(5, 2);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            // Erasing the account keeps the driver's operational history.
            entity.HasOne(x => x.User)
                .WithMany()
                .HasForeignKey(x => x.UserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Vehicle>(entity =>
        {
            entity.Property(x => x.Make).HasMaxLength(64);
            entity.Property(x => x.Model).HasMaxLength(64);
            entity.Property(x => x.Plate).HasMaxLength(16);
            entity.HasOne(x => x.Driver)
                .WithMany(x => x.Vehicles)
                .HasForeignKey(x => x.DriverId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.VehicleClass)
                .WithMany()
                .HasForeignKey(x => x.VehicleClassId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<DriverDocument>(entity =>
        {
            entity.Property(x => x.Type).HasConversion<string>().HasMaxLength(32);
            entity.Property(x => x.FileKey).HasMaxLength(256);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            entity.HasOne(x => x.Driver)
                .WithMany()
                .HasForeignKey(x => x.DriverId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.ReviewedBy)
                .WithMany()
                .HasForeignKey(x => x.ReviewedByUserId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<DriverApplication>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(128);
            entity.Property(x => x.Phone).HasMaxLength(32);
            // 320 is the maximum length of an email address (64 local + @ + 255 domain).
            entity.Property(x => x.Email).HasMaxLength(320);
            entity.Property(x => x.City).HasMaxLength(128);
            entity.Property(x => x.VehicleDesc).HasMaxLength(512);
            entity.Property(x => x.Languages).HasMaxLength(256);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
        });

        modelBuilder.Entity<DriverAvailabilityBlock>(entity =>
        {
            entity.HasIndex(x => new { x.DriverId, x.Date }).IsUnique();
            entity.HasOne(x => x.Driver)
                .WithMany()
                .HasForeignKey(x => x.DriverId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}
