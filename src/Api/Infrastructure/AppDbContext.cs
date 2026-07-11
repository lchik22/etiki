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
    }
}
