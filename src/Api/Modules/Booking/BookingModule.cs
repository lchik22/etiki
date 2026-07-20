using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Api.Modules.Booking;

public static class BookingModule
{
    public static IServiceCollection AddBookingModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<BookingOptions>()
            .Bind(configuration.GetSection(BookingOptions.SectionName))
            .Validate(options => options.CommissionDefaultPct is >= 0 and <= 100,
                "Booking:CommissionDefaultPct must be between zero and 100.")
            .Validate(options => options.MinLeadTimeHours > 0,
                "Booking:MinLeadTimeHours must be greater than zero.")
            .Validate(options => options.MaxBookingHorizonDays > 0,
                "Booking:MaxBookingHorizonDays must be greater than zero.")
            .Validate(options => options.MaxBookingHorizonDays * 24L >= options.MinLeadTimeHours,
                "Booking:MaxBookingHorizonDays must not be shorter than the minimum lead time.")
            .Validate(options => options.CancellationPartialRefundHours > 0,
                "Booking:CancellationPartialRefundHours must be greater than zero.")
            .Validate(options =>
                    options.CancellationFullRefundHours > options.CancellationPartialRefundHours,
                "Booking:CancellationFullRefundHours must be later than the partial-refund threshold.")
            .Validate(options => options.CancellationPartialRefundPct is > 0 and < 100,
                "Booking:CancellationPartialRefundPct must be between zero and 100, exclusive.")
            .Validate(options => options.DispatchReminderMinutes > 0,
                "Booking:DispatchReminderMinutes must be greater than zero.")
            .Validate(options => options.ConfirmationEscalationMinutes > options.DispatchReminderMinutes,
                "Booking:ConfirmationEscalationMinutes must be later than the dispatch reminder.")
            .Validate(options => options.ConfirmationExpiryMinutes > options.ConfirmationEscalationMinutes,
                "Booking:ConfirmationExpiryMinutes must be later than the ops escalation.")
            .Validate(options => options.PaymentAbandonMinutes > 0,
                "Booking:PaymentAbandonMinutes must be greater than zero.")
            .Validate(options => options.TripReminderHours > 0,
                "Booking:TripReminderHours must be greater than zero.")
            .Validate(options => options.AutoCompleteDelayHours > 0,
                "Booking:AutoCompleteDelayHours must be greater than zero.")
            .Validate(options => options.SweepBatchSize > 0,
                "Booking:SweepBatchSize must be greater than zero.")
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<BookingPickupWindow>();
        services.AddSingleton<BookingRefundCalculator>();
        services.AddSingleton<IBookingManageLinkService, BookingManageLinkService>();
        services.AddScoped<IBookingQuoteService, BookingQuoteService>();
        services.AddScoped<IBookingSubmissionService, BookingSubmissionService>();
        services.AddScoped<IBookingStateMachine, BookingStateMachine>();
        services.AddScoped<IBookingDispatchService, BookingDispatchService>();
        services.AddScoped<IBookingSweepService, BookingSweepService>();
        return services;
    }
}
