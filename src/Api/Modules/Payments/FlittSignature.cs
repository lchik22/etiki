using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Api.Modules.Payments;

/// <summary>Builds and verifies Flitt's alphabetically ordered SHA-1 protocol signature.</summary>
public static class FlittSignature
{
    private static readonly HashSet<string> ExcludedParameters =
        ["signature", "response_signature_string"];

    public static string Generate(
        string paymentSecret,
        IReadOnlyDictionary<string, object?> parameters)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(paymentSecret);

        var values = parameters
            .Where(parameter => !ExcludedParameters.Contains(parameter.Key))
            .Select(parameter => new
            {
                parameter.Key,
                Value = CanonicalValue(parameter.Value),
            })
            .Where(parameter => !string.IsNullOrEmpty(parameter.Value))
            .OrderBy(parameter => parameter.Key, StringComparer.Ordinal)
            .Select(parameter => parameter.Value!);
        var signatureText = string.Join('|', values.Prepend(paymentSecret));
        var hash = SHA1.HashData(Encoding.UTF8.GetBytes(signatureText));
        return Convert.ToHexStringLower(hash);
    }

    public static bool Verify(string paymentSecret, JsonElement parameters)
    {
        if (parameters.ValueKind != JsonValueKind.Object
            || !parameters.TryGetProperty("signature", out var signatureElement)
            || signatureElement.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        var signature = signatureElement.GetString();
        if (signature is null || signature.Length != 40)
        {
            return false;
        }

        var canonical = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var property in parameters.EnumerateObject())
        {
            if (ExcludedParameters.Contains(property.Name))
            {
                continue;
            }

            canonical[property.Name] = property.Value.ValueKind switch
            {
                JsonValueKind.String => property.Value.GetString(),
                JsonValueKind.Number => property.Value.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Null => null,
                _ => null,
            };

            if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
            {
                return false;
            }
        }

        byte[] supplied;
        try
        {
            supplied = Convert.FromHexString(signature);
        }
        catch (FormatException)
        {
            return false;
        }

        var expected = Convert.FromHexString(Generate(paymentSecret, canonical));
        return CryptographicOperations.FixedTimeEquals(supplied, expected);
    }

    private static string? CanonicalValue(object? value) => value switch
    {
        null => null,
        string text => text,
        bool boolean => boolean ? "true" : "false",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString(),
    };
}
