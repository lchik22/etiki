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

    public DbSet<FxRate> FxRates => Set<FxRate>();

    public DbSet<Driver> Drivers => Set<Driver>();

    public DbSet<Vehicle> Vehicles => Set<Vehicle>();

    public DbSet<DriverDocument> DriverDocuments => Set<DriverDocument>();

    public DbSet<DriverApplication> DriverApplications => Set<DriverApplication>();

    public DbSet<CustomTripRequest> CustomTripRequests => Set<CustomTripRequest>();

    public DbSet<ContentPage> ContentPages => Set<ContentPage>();

    public DbSet<DriverAvailabilityBlock> DriverAvailabilityBlocks => Set<DriverAvailabilityBlock>();

    public DbSet<AuditLogEntry> AuditLog => Set<AuditLogEntry>();

    public DbSet<Booking> Bookings => Set<Booking>();

    public DbSet<BookingAddOn> BookingAddOns => Set<BookingAddOn>();

    public DbSet<BookingStateTransition> BookingStateTransitions => Set<BookingStateTransition>();

    public DbSet<BookingDispatchOffer> BookingDispatchOffers => Set<BookingDispatchOffer>();

    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public DbSet<Payment> Payments => Set<Payment>();

    public DbSet<PaymentEvent> PaymentEvents => Set<PaymentEvent>();

    public DbSet<Refund> Refunds => Set<Refund>();

    public DbSet<Payout> Payouts => Set<Payout>();

    public DbSet<PayoutItem> PayoutItems => Set<PayoutItem>();

    public DbSet<Review> Reviews => Set<Review>();

    public DbSet<ConsentRecord> ConsentRecords => Set<ConsentRecord>();

    public DbSet<StorageDeletionTombstone> StorageDeletionTombstones => Set<StorageDeletionTombstone>();

    public DbSet<TravelerErasure> TravelerErasures => Set<TravelerErasure>();

    public DbSet<TelegramLinkCode> TelegramLinkCodes => Set<TelegramLinkCode>();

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
            entity.Property(x => x.DeliveryKey).HasMaxLength(36);
            entity.Property(x => x.ProviderRef).HasMaxLength(256);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            // Failed attempts remain individually visible, while a successful
            // delivery key can be committed only once across worker retries.
            entity.HasIndex(x => x.DeliveryKey)
                .IsUnique()
                .HasDatabaseName("IX_EmailLogs_DeliveryKey_Sent")
                .HasFilter("\"DeliveryKey\" IS NOT NULL AND \"Status\" = 'Sent'");
        });

        ConfigureCatalog(modelBuilder);
        ConfigureBooking(modelBuilder);
        ConfigurePayments(modelBuilder);
        ConfigureReviews(modelBuilder);
        ConfigureCompliance(modelBuilder);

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

    private static void ConfigureCompliance(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<ConsentRecord>(entity =>
        {
            entity.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            entity.Property(x => x.Context).HasConversion<string>().HasMaxLength(16);
            entity.Property(x => x.PolicyVersion).HasMaxLength(64);
            entity.Property(x => x.SubjectEmail).HasMaxLength(320);
            entity.HasIndex(x => new { x.SubjectUserId, x.AtUtc });
            entity.HasIndex(x => new { x.BookingId, x.Kind }).IsUnique();
            entity.HasIndex(x => new { x.SubjectEmail, x.AtUtc });
            entity.ToTable(table => table.HasCheckConstraint(
                ConsentRecord.SubjectConstraintName,
                "(\"Context\" = 'Signup'"
                + " AND \"SubjectUserId\" IS NOT NULL"
                + " AND \"BookingId\" IS NULL"
                + " AND \"SubjectEmail\" IS NULL)"
                + " OR (\"Context\" = 'Booking'"
                + " AND \"SubjectUserId\" IS NULL"
                + " AND \"BookingId\" IS NOT NULL"
                + " AND length(btrim(\"SubjectEmail\")) > 0)"));
            entity.HasOne(x => x.SubjectUser)
                .WithMany()
                .HasForeignKey(x => x.SubjectUserId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Booking)
                .WithMany()
                .HasForeignKey(x => x.BookingId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<StorageDeletionTombstone>(entity =>
        {
            entity.Property(x => x.Bucket).HasMaxLength(64);
            entity.Property(x => x.ObjectKey).HasMaxLength(256);
            entity.Property(x => x.Reason).HasMaxLength(64);
            entity.HasIndex(x => new { x.Bucket, x.ObjectKey }).IsUnique();
            entity.HasIndex(x => new { x.OffsiteDeletedAtUtc, x.Id });
            entity.ToTable(table => table.HasCheckConstraint(
                StorageDeletionTombstone.SafeTargetConstraintName,
                "\"Bucket\" = 'docs'"
                + " AND \"ObjectKey\" ~ '^[A-Za-z0-9][A-Za-z0-9._/-]*$'"
                + " AND position('..' in \"ObjectKey\") = 0"));
        });

        modelBuilder.Entity<TravelerErasure>(entity =>
        {
            entity.HasIndex(x => x.AtUtc);
            entity.ToTable(table => table.HasCheckConstraint(
                TravelerErasure.NonNegativeCountsConstraintName,
                "\"AccountCount\" >= 0"
                + " AND \"BookingCount\" >= 0"
                + " AND \"ReviewCount\" >= 0"
                + " AND \"CustomTripRequestCount\" >= 0"
                + " AND \"ConsentRecordCount\" >= 0"
                + " AND \"EmailLogCount\" >= 0"));
            entity.HasOne(x => x.ExecutedByUser)
                .WithMany()
                .HasForeignKey(x => x.ExecutedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureReviews(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Review>(entity =>
        {
            entity.Property(x => x.Text).HasMaxLength(2000);
            entity.Property(x => x.Status)
                .HasConversion<string>()
                .HasMaxLength(16)
                .IsConcurrencyToken();
            entity.Property(x => x.RejectionReason).HasMaxLength(512);
            entity.HasIndex(x => x.BookingId)
                .IsUnique()
                .HasDatabaseName(Review.OnePerBookingIndexName);
            entity.HasIndex(x => new { x.Status, x.SubmittedAtUtc });
            entity.HasIndex(x => new { x.DriverId, x.Status, x.SubmittedAtUtc });
            entity.HasIndex(x => new { x.RouteProductId, x.Status, x.SubmittedAtUtc });
            entity.ToTable(table =>
            {
                table.HasCheckConstraint(
                    Review.ValidRatingConstraintName,
                    "\"Rating\" BETWEEN 1 AND 5");
                table.HasCheckConstraint(
                    Review.ValidModerationConstraintName,
                    "(\"Status\" = 'Pending'"
                    + " AND \"ModeratedAtUtc\" IS NULL"
                    + " AND \"ModeratedByUserId\" IS NULL"
                    + " AND \"RejectionReason\" IS NULL)"
                    + " OR (\"Status\" = 'Approved'"
                    + " AND \"ModeratedAtUtc\" IS NOT NULL"
                    + " AND \"ModeratedByUserId\" IS NOT NULL"
                    + " AND \"RejectionReason\" IS NULL)"
                    + " OR (\"Status\" = 'Rejected'"
                    + " AND \"ModeratedAtUtc\" IS NOT NULL"
                    + " AND \"ModeratedByUserId\" IS NOT NULL"
                    + " AND length(btrim(\"RejectionReason\")) > 0)");
            });
            entity.HasOne(x => x.Booking)
                .WithMany()
                .HasForeignKey(x => x.BookingId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Driver)
                .WithMany()
                .HasForeignKey(x => x.DriverId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.RouteProduct)
                .WithMany()
                .HasForeignKey(x => x.RouteProductId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.ModeratedByUser)
                .WithMany()
                .HasForeignKey(x => x.ModeratedByUserId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigurePayments(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Payment>(entity =>
        {
            entity.Property(x => x.Provider).HasMaxLength(32);
            entity.Property(x => x.ProviderReference).HasMaxLength(1024);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            entity.HasIndex(x => x.BookingId).IsUnique();
            entity.HasIndex(x => new { x.Provider, x.ProviderReference })
                .IsUnique()
                .HasFilter("\"ProviderReference\" IS NOT NULL");
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Payments_PositiveAmount", "\"AmountTetri\" > 0"));
            entity.HasOne(x => x.Booking)
                .WithOne(x => x.Payment)
                .HasForeignKey<Payment>(x => x.BookingId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PaymentEvent>(entity =>
        {
            entity.Property(x => x.Provider).HasMaxLength(32);
            entity.Property(x => x.ProviderReference).HasMaxLength(1024);
            entity.Property(x => x.RawPayloadJson).HasColumnType("text");
            entity.Property(x => x.ResolvedStatus).HasConversion<string?>().HasMaxLength(16);
            entity.Property(x => x.Note).HasMaxLength(256);
            entity.HasIndex(x => new { x.PaymentId, x.ReceivedAtUtc });
            entity.HasOne(x => x.Payment)
                .WithMany()
                .HasForeignKey(x => x.PaymentId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Refund>(entity =>
        {
            entity.Property(x => x.SourceKey).HasMaxLength(128);
            entity.Property(x => x.Reason).HasMaxLength(256);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            entity.Property(x => x.ProviderReference).HasMaxLength(1024);
            entity.HasIndex(x => new { x.PaymentId, x.CreatedAtUtc });
            // Provider status exposes only the cumulative reversed amount for
            // an order. Serializing unresolved refunds makes that total
            // attributable to exactly one local refund row.
            entity.HasIndex(x => x.PaymentId)
                .IsUnique()
                .HasDatabaseName(Refund.OneInitiatedPerPaymentIndexName)
                .HasFilter("\"Status\" = 'Initiated'");
            entity.HasIndex(x => x.SourceKey).IsUnique();
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_Refunds_PositiveAmount", "\"AmountTetri\" > 0"));
            entity.HasOne(x => x.Payment)
                .WithMany()
                .HasForeignKey(x => x.PaymentId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Payout>(entity =>
        {
            entity.Property(x => x.BankReference).HasMaxLength(128);
            entity.HasIndex(x => new { x.DriverId, x.PeriodFrom, x.PeriodTo })
                .IsUnique()
                .HasDatabaseName(Payout.UniquePeriodIndexName);
            entity.ToTable(table =>
            {
                table.HasCheckConstraint(
                    Payout.ValidPeriodConstraintName,
                    "EXTRACT(ISODOW FROM \"PeriodFrom\") = 1"
                    + " AND \"PeriodTo\" = \"PeriodFrom\" + 6");
                table.HasCheckConstraint(
                    Payout.SettlementConstraintName,
                    "(\"PaidAtUtc\" IS NULL AND \"BankReference\" IS NULL)"
                    + " OR (\"PaidAtUtc\" IS NOT NULL"
                    + " AND length(btrim(\"BankReference\")) > 0)");
            });
            entity.HasOne(x => x.Driver)
                .WithMany()
                .HasForeignKey(x => x.DriverId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PayoutItem>(entity =>
        {
            entity.HasIndex(x => x.BookingId)
                .IsUnique()
                .HasDatabaseName(PayoutItem.UniqueBookingIndexName);
            entity.ToTable(table => table.HasCheckConstraint(
                PayoutItem.AmountsConstraintName,
                "\"GrossTetri\" > 0"
                + " AND \"CommissionTetri\" >= 0"
                + " AND \"CommissionTetri\" <= \"GrossTetri\""
                + " AND (\"NetTetri\" = \"GrossTetri\" - \"CommissionTetri\""
                + " OR \"NetTetri\" = -\"CommissionTetri\")"));
            entity.HasOne(x => x.Payout)
                .WithMany(x => x.Items)
                .HasForeignKey(x => x.PayoutId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Booking)
                .WithMany()
                .HasForeignKey(x => x.BookingId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }

    private static void ConfigureBooking(ModelBuilder modelBuilder)
    {
        // Public booking codes draw their number from a shared sequence so
        // creation never races on a max()+1 lookup.
        modelBuilder.HasSequence<long>(BookingDatabase.PublicCodeSequence);

        modelBuilder.Entity<Booking>(entity =>
        {
            entity.Property(x => x.PublicCode).HasMaxLength(16);
            entity.HasIndex(x => x.PublicCode).IsUnique();
            entity.Property(x => x.PickupText).HasMaxLength(512);
            entity.Property(x => x.DropoffText).HasMaxLength(512);
            entity.Property(x => x.FlightNumber).HasMaxLength(16);
            entity.Property(x => x.Notes).HasMaxLength(2048);
            entity.Property(x => x.AdminNotes).HasMaxLength(2048);
            entity.Property(x => x.ContactName).HasMaxLength(128);
            // 320 is the maximum length of an email address (64 local + @ + 255 domain).
            entity.Property(x => x.ContactEmail).HasMaxLength(320);
            entity.Property(x => x.ContactPhone).HasMaxLength(32);
            entity.Property(x => x.Locale).HasMaxLength(8);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(32);
            entity.Property(x => x.Source).HasConversion<string>().HasMaxLength(16);
            entity.Property(x => x.PaymentMethod).HasConversion<string>().HasMaxLength(16);
            entity.Property(x => x.CollectedBy).HasConversion<string>().HasMaxLength(16);
            entity.Property(x => x.DispatchMode).HasConversion<string>().HasMaxLength(16);
            entity.Property(x => x.PriceSnapshotJson).HasColumnType("jsonb");
            entity.Property(x => x.CommissionPct).HasPrecision(5, 2);

            // One confirmed booking per driver per date. The confirm transaction
            // locks only the booking being confirmed, so two bookings racing to
            // confirm the same driver cannot see each other; this index is the
            // authoritative guard and the confirm path folds a violation into a
            // date-conflict decline.
            entity.HasIndex(x => new { x.DriverId, x.TravelDate })
                .IsUnique()
                .HasDatabaseName(BookingDatabase.OneConfirmedPerDriverDateIndex)
                .HasFilter("\"Status\" = 'Confirmed'");

            // The per-minute window sweeps scan by status and state-entry time.
            entity.HasIndex(x => new { x.Status, x.StatusChangedAtUtc });

            // Bookings are business records; the catalog rows they reference
            // cannot be deleted from under them.
            entity.HasOne(x => x.RouteProduct)
                .WithMany()
                .HasForeignKey(x => x.RouteProductId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.VehicleClass)
                .WithMany()
                .HasForeignKey(x => x.VehicleClassId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Driver)
                .WithMany()
                .HasForeignKey(x => x.DriverId)
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.RequestedDriver)
                .WithMany()
                .HasForeignKey(x => x.RequestedDriverId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<BookingAddOn>(entity =>
        {
            entity.HasIndex(x => new { x.BookingId, x.AddOnId }).IsUnique();
            entity.HasOne(x => x.Booking)
                .WithMany(x => x.AddOns)
                .HasForeignKey(x => x.BookingId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.AddOn)
                .WithMany()
                .HasForeignKey(x => x.AddOnId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<BookingStateTransition>(entity =>
        {
            entity.Property(x => x.FromStatus).HasConversion<string?>().HasMaxLength(32);
            entity.Property(x => x.ToStatus).HasConversion<string>().HasMaxLength(32);
            entity.Property(x => x.ActorType).HasConversion<string>().HasMaxLength(16);
            entity.Property(x => x.Note).HasMaxLength(256);
            // The admin timeline reads a booking's history in order.
            entity.HasIndex(x => new { x.BookingId, x.AtUtc });
            entity.HasOne(x => x.Booking)
                .WithMany()
                .HasForeignKey(x => x.BookingId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<BookingDispatchOffer>(entity =>
        {
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            entity.Property(x => x.DeclineReason).HasMaxLength(64);
            entity.Property(x => x.Note).HasMaxLength(128);
            // One offer per driver per booking; late duplicate responses update
            // nothing and are answered from this row's status.
            entity.HasIndex(x => new { x.BookingId, x.DriverId }).IsUnique();
            // Confirming a driver withdraws their open offers on other bookings
            // of the same date, which is looked up by driver.
            entity.HasIndex(x => x.DriverId);
            entity.HasOne(x => x.Booking)
                .WithMany()
                .HasForeignKey(x => x.BookingId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Driver)
                .WithMany()
                .HasForeignKey(x => x.DriverId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<OutboxMessage>(entity =>
        {
            entity.Property(x => x.Type).HasMaxLength(64);
            entity.Property(x => x.PayloadJson).HasColumnType("jsonb");
            entity.Property(x => x.LastError).HasMaxLength(4096);
            // The processor polls for unprocessed rows; the partial index keeps
            // that scan independent of the processed backlog awaiting purge.
            entity.HasIndex(x => x.NextAttemptAtUtc).HasFilter("\"ProcessedAtUtc\" IS NULL");
            // The retention sweep deletes processed rows by age.
            entity.HasIndex(x => x.ProcessedAtUtc);
        });

        modelBuilder.Entity<TelegramLinkCode>(entity =>
        {
            entity.Property(x => x.CodeHash).HasMaxLength(64);
            entity.HasIndex(x => x.CodeHash).IsUnique();
            // Reissuing a link replaces the driver's one current code.
            entity.HasIndex(x => x.DriverId).IsUnique();
            entity.HasOne(x => x.Driver)
                .WithMany()
                .HasForeignKey(x => x.DriverId)
                .OnDelete(DeleteBehavior.Cascade);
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

        modelBuilder.Entity<FxRate>(entity =>
        {
            entity.Property(x => x.CurrencyCode).HasMaxLength(3);
            entity.Property(x => x.GelPerUnit).HasPrecision(18, 8);
            entity.HasIndex(x => new { x.RateDate, x.CurrencyCode }).IsUnique();
            entity.ToTable(table =>
            {
                table.HasCheckConstraint("CK_FxRates_PositiveRate", "\"GelPerUnit\" > 0");
                table.HasCheckConstraint(
                    "CK_FxRates_SupportedCurrency",
                    "\"CurrencyCode\" IN ('USD', 'EUR')");
            });
        });

        modelBuilder.Entity<Driver>(entity =>
        {
            entity.ToTable(table =>
            {
                table.HasCheckConstraint(
                    Driver.ActivePhotoConstraintName,
                    "\"Status\" <> 'Active' OR (\"Photo\" IS NOT NULL AND \"Photo\" !~ '^[[:space:]]*$')");
                table.HasCheckConstraint(
                    Driver.OffboardedTimestampConstraintName,
                    "(\"Status\" = 'Offboarded' AND \"OffboardedAtUtc\" IS NOT NULL)"
                    + " OR (\"Status\" <> 'Offboarded' AND \"OffboardedAtUtc\" IS NULL)");
            });
            // One driver record per account; multiple unlinked records may coexist.
            entity.HasIndex(x => x.UserId).IsUnique();
            // One private Telegram chat may authorize only one driver record.
            entity.HasIndex(x => x.TelegramChatId)
                .IsUnique()
                .HasFilter("\"TelegramChatId\" IS NOT NULL");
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

        modelBuilder.Entity<ContentPage>(entity =>
        {
            entity.Property(x => x.Slug).HasMaxLength(128);
            entity.Property(x => x.Locale).HasMaxLength(8);
            entity.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16);
            entity.Property(x => x.Title).HasMaxLength(256);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            entity.Property(x => x.SeoTitle).HasMaxLength(256);
            entity.Property(x => x.SeoDescription).HasMaxLength(512);
            // One page per slug per language; the same slug is republished per locale.
            entity.HasIndex(x => new { x.Slug, x.Locale }).IsUnique();
            // The public guide list and page lookups filter on exactly these.
            entity.HasIndex(x => new { x.Kind, x.Locale, x.Status });
        });

        modelBuilder.Entity<CustomTripRequest>(entity =>
        {
            entity.Property(x => x.Name).HasMaxLength(128);
            // 320 is the maximum length of an email address (64 local + @ + 255 domain).
            entity.Property(x => x.Email).HasMaxLength(320);
            entity.Property(x => x.Phone).HasMaxLength(32);
            entity.Property(x => x.Description).HasMaxLength(4000);
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            // A submitted range must run forwards; either end may be absent when
            // the traveler has no firm dates yet.
            entity.ToTable(table => table.HasCheckConstraint(
                "CK_CustomTripRequests_DateRangeOrdered",
                "\"DateFrom\" IS NULL OR \"DateTo\" IS NULL OR \"DateTo\" >= \"DateFrom\""));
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
