using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Api.Tests;

/// <summary>
/// Boots the API in a "Testing" environment: no database is required and startup
/// migration is disabled, so pipeline-level tests run without external services.
/// Subclass and override <see cref="ConfigureWebHost"/> to layer extra settings.
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("MIGRATE_ON_START", "false");
        builder.UseSetting("Jobs:Enabled", "false");
        // Most integration tests share one in-memory client address and are not
        // rate-limit tests. Keep their budget high; the dedicated partition
        // fixture overrides this to exercise the launch limits.
        builder.UseSetting("RateLimiting:AuthenticationPermitLimit", "10000");
        builder.UseSetting("RateLimiting:BookingSubmitPermitLimit", "10000");
        builder.UseSetting("RateLimiting:PublicFormPermitLimit", "10000");
        // Host start validates that a signing key of at least 32 bytes exists.
        builder.UseSetting("Jwt:SigningKey", "unit-test-signing-key-0123456789abcdef");
    }
}
