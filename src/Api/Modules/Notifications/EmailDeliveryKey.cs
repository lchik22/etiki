using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Api.Domain;

namespace Api.Modules.Notifications;

public static class EmailDeliveryKey
{
    // Fixed namespace for deterministic UUID v5 names. It carries no authority
    // and exists only to keep application delivery ids separate from other ids.
    private static readonly Guid NamespaceId = new("9f2c64e2-fdf3-4cae-8fb7-1803cc8dcb9a");

    public static string For(OutboxMessage message)
    {
        var name = FormattableString.Invariant(
            $"{message.Id}:{message.CreatedAtUtc.Ticks}:{message.Type}");
        Span<byte> namespaceBytes = stackalloc byte[16];
        NamespaceId.TryWriteBytes(namespaceBytes, bigEndian: true, out _);
        var nameBytes = Encoding.UTF8.GetBytes(name);
        var input = new byte[namespaceBytes.Length + nameBytes.Length];
        namespaceBytes.CopyTo(input);
        nameBytes.CopyTo(input.AsSpan(namespaceBytes.Length));

        // UUID v5 specifies SHA-1 for deterministic namespacing. This is not a
        // security use: no secret, signature, or collision resistance depends on it.
        Span<byte> uuidBytes = stackalloc byte[16];
        SHA1.HashData(input).AsSpan(0, uuidBytes.Length).CopyTo(uuidBytes);
        uuidBytes[6] = (byte)((uuidBytes[6] & 0x0f) | 0x50);
        uuidBytes[8] = (byte)((uuidBytes[8] & 0x3f) | 0x80);
        return new Guid(uuidBytes, bigEndian: true).ToString("D", CultureInfo.InvariantCulture);
    }
}
