using Microsoft.AspNetCore.Hosting;

namespace Api.Tests;

public sealed class HangfireApiFactory : PostgresApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Jobs:Enabled", "true");
        builder.UseSetting("Jobs:WorkerCount", "1");
    }
}
