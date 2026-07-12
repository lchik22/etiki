namespace Api.Modules.Booking;

public static class BookingModule
{
    public static IServiceCollection AddBookingModule(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<BookingOptions>(configuration.GetSection(BookingOptions.SectionName));
        services.AddScoped<IBookingStateMachine, BookingStateMachine>();
        services.AddScoped<IBookingDispatchService, BookingDispatchService>();
        return services;
    }
}
