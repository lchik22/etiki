using Api.Infrastructure.Outbox;

namespace Api.Modules.Payments;

public static class PaymentsModule
{
    public static IServiceCollection AddPaymentsModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var provider = configuration[$"{PaymentsOptions.SectionName}:Provider"]
            ?.Trim()
            .ToLowerInvariant() ?? PaymentProviderNames.Fake;
        if (provider is not PaymentProviderNames.Fake and not PaymentProviderNames.Flitt)
        {
            throw new InvalidOperationException(
                "Payments:Provider must be either 'fake' or 'flitt'.");
        }

        services.AddOptions<PaymentsOptions>()
            .Bind(configuration.GetSection(PaymentsOptions.SectionName))
            .Validate(options => !string.IsNullOrWhiteSpace(options.Provider)
                    && options.Provider.Trim().ToLowerInvariant()
                        is PaymentProviderNames.Fake or PaymentProviderNames.Flitt,
                "Payments:Provider must be either 'fake' or 'flitt'.")
            .ValidateOnStart();

        services.AddOptions<FakePaymentGatewayOptions>()
            .Bind(configuration.GetSection(FakePaymentGatewayOptions.SectionName))
            .Validate(options => options.Outcome is FakePaymentOutcomes.Success or FakePaymentOutcomes.Failure,
                "Payments:Fake:Outcome must be either 'success' or 'failure'.")
            .ValidateOnStart();

        services.AddOptions<FlittPaymentGatewayOptions>()
            .Bind(configuration.GetSection(FlittPaymentGatewayOptions.SectionName))
            .Validate(options => provider != PaymentProviderNames.Flitt || options.MerchantId > 0,
                "Payments:Flitt:MerchantId must be positive when Flitt is selected.")
            .Validate(options => provider != PaymentProviderNames.Flitt
                    || !string.IsNullOrWhiteSpace(options.PaymentSecret),
                "Payments:Flitt:PaymentSecret is required when Flitt is selected.")
            .ValidateOnStart();

        services.AddScoped<PaymentCallbackIngressService>();
        services.AddScoped<IPaymentReconciliationService, PaymentReconciliationService>();
        services.AddScoped<IPayoutGenerationService, PayoutGenerationService>();
        services.AddScoped<IOutboxMessageHandler, PaymentCallbackOutboxHandler>();
        services.AddScoped<IOutboxMessageHandler, PaymentCaptureOutboxHandler>();
        services.AddScoped<IOutboxMessageHandler, PaymentRefundOutboxHandler>();
        services.AddScoped<IOutboxMessageHandler, PaymentReconciliationAlertHandler>();

        if (provider == PaymentProviderNames.Flitt)
        {
            services.AddHttpClient<FlittPaymentGateway>(client =>
            {
                client.BaseAddress = FlittPaymentGateway.ApiBaseAddress;
                // Flitt abandons callbacks after 30 seconds. Keeping every API
                // call below that boundary leaves time for local persistence and
                // a successful callback acknowledgement.
                client.Timeout = TimeSpan.FromSeconds(20);
            });
            services.AddTransient<IPaymentGateway>(serviceProvider =>
                serviceProvider.GetRequiredService<FlittPaymentGateway>());
            return services;
        }

        services.AddSingleton<IPaymentGateway, FakePaymentGateway>();
        return services;
    }
}
