namespace Api.Modules.Payments;

/// <summary>A safe, provider-boundary failure that never embeds request bodies or credentials.</summary>
public sealed class PaymentGatewayException(string message) : Exception(message);
