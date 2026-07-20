namespace Api.Modules.Payments;

public static class PaymentsModule
{
    public static IServiceCollection AddPaymentsModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<PaymentsOptions>()
            .Bind(configuration.GetSection(PaymentsOptions.SectionName))
            .Validate(options => options.Provider is PaymentProviderNames.Fake or PaymentProviderNames.Flitt,
                "Payments:Provider must be either 'fake' or 'flitt'.")
            .ValidateOnStart();

        services.AddOptions<FakePaymentGatewayOptions>()
            .Bind(configuration.GetSection(FakePaymentGatewayOptions.SectionName))
            .Validate(options => options.Outcome is FakePaymentOutcomes.Success or FakePaymentOutcomes.Failure,
                "Payments:Fake:Outcome must be either 'success' or 'failure'.")
            .ValidateOnStart();

        var provider = configuration[$"{PaymentsOptions.SectionName}:Provider"]
            ?.Trim()
            .ToLowerInvariant() ?? PaymentProviderNames.Fake;

        if (provider == PaymentProviderNames.Flitt)
        {
            throw new InvalidOperationException(
                "The Flitt payment provider is not available in this build.");
        }

        services.AddSingleton<IPaymentGateway, FakePaymentGateway>();
        return services;
    }
}
