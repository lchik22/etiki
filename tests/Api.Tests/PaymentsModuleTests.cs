using Api.Modules.Payments;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Api.Tests;

public sealed class PaymentsModuleTests
{
    [Fact]
    public void AddPaymentsModule_ShouldResolveFlitt_WhenConfigured()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddPaymentsModule(Configuration(new Dictionary<string, string?>
        {
            ["Payments:Provider"] = "flitt",
            ["Payments:Flitt:MerchantId"] = "1549901",
            ["Payments:Flitt:PaymentSecret"] = "sandbox-payment-secret",
        }));
        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<IPaymentGateway>().Should().BeOfType<FlittPaymentGateway>();
    }

    [Fact]
    public void AddPaymentsModule_ShouldFailClosed_WhenFlittCredentialsAreMissing()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddPaymentsModule(Configuration(new Dictionary<string, string?>
        {
            ["Payments:Provider"] = "flitt",
        }));
        using var provider = services.BuildServiceProvider();

        var act = () => provider.GetRequiredService<IPaymentGateway>();

        act.Should().Throw<OptionsValidationException>();
    }

    [Fact]
    public void AddPaymentsModule_ShouldRejectUnknownProvider_WithoutFakeFallback()
    {
        var services = new ServiceCollection();
        var configuration = Configuration(new Dictionary<string, string?>
        {
            ["Payments:Provider"] = "unknown",
        });

        var act = () => services.AddPaymentsModule(configuration);

        act.Should().Throw<InvalidOperationException>()
            .WithMessage("Payments:Provider must be either 'fake' or 'flitt'.");
    }

    private static IConfiguration Configuration(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();
}
