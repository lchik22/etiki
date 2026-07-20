using Microsoft.AspNetCore.Hosting;

namespace Api.Tests;

public sealed class SweepApiFactory : PostgresApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Booking:DispatchReminderMinutes", "1");
        builder.UseSetting("Booking:ConfirmationEscalationMinutes", "2");
        builder.UseSetting("Booking:ConfirmationExpiryMinutes", "5");
        builder.UseSetting("Booking:PaymentAbandonMinutes", "5");
    }
}
