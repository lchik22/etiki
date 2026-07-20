namespace Api.Modules.Payments;

/// <summary>A safe, provider-boundary failure that never embeds request bodies or credentials.</summary>
public class PaymentGatewayException : Exception
{
    public PaymentGatewayException(string message)
        : base(message)
    {
    }

    public PaymentGatewayException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>A callback that cannot be trusted enough to trigger an authoritative lookup.</summary>
public sealed class PaymentCallbackAuthenticationException : PaymentGatewayException
{
    public PaymentCallbackAuthenticationException(string message)
        : base(message)
    {
    }

    public PaymentCallbackAuthenticationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>The authenticated provider order does not exist.</summary>
public sealed class PaymentGatewayOrderNotFoundException : PaymentGatewayException
{
    public PaymentGatewayOrderNotFoundException(string providerReference)
        : base("The payment provider order does not exist.")
    {
        ProviderReference = providerReference;
    }

    public string ProviderReference { get; }
}
