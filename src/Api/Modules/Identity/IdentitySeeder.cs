using Api.Domain;
using Microsoft.AspNetCore.Identity;

namespace Api.Modules.Identity;

/// <summary>
/// Idempotent startup seeding: the fixed role set always; the admin account when
/// <c>Admin:Email</c> / <c>Admin:Password</c> are configured. Existing users are
/// never modified, so rotating the admin password happens through the application,
/// not by re-seeding.
/// </summary>
public static class IdentitySeeder
{
    public static async Task SeedAsync(IServiceProvider services)
    {
        var roleManager = services.GetRequiredService<RoleManager<AppRole>>();
        foreach (var role in RoleNames.All)
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                ThrowOnError(await roleManager.CreateAsync(new AppRole(role)), $"role '{role}'");
            }
        }

        var configuration = services.GetRequiredService<IConfiguration>();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(IdentitySeeder));
        var adminEmail = configuration["Admin:Email"];
        var adminPassword = configuration["Admin:Password"];
        if (string.IsNullOrWhiteSpace(adminEmail) || string.IsNullOrWhiteSpace(adminPassword))
        {
            logger.LogWarning("Admin:Email / Admin:Password not configured; no admin user seeded");
            return;
        }

        var userManager = services.GetRequiredService<UserManager<AppUser>>();
        var admin = await userManager.FindByEmailAsync(adminEmail);
        if (admin is null)
        {
            admin = new AppUser
            {
                UserName = adminEmail,
                Email = adminEmail,
                EmailConfirmed = true,
            };
            ThrowOnError(await userManager.CreateAsync(admin, adminPassword), "admin user");
            logger.LogInformation("Admin user seeded");
        }

        if (!await userManager.IsInRoleAsync(admin, RoleNames.Admin))
        {
            ThrowOnError(await userManager.AddToRoleAsync(admin, RoleNames.Admin), "admin role assignment");
        }
    }

    private static void ThrowOnError(IdentityResult result, string subject)
    {
        if (!result.Succeeded)
        {
            var errors = string.Join("; ", result.Errors.Select(e => e.Description));
            throw new InvalidOperationException($"Seeding {subject} failed: {errors}");
        }
    }
}
