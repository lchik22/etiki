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
    }
}
