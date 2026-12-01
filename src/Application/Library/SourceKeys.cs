using System.Security.Cryptography;

namespace Application.Library;

// The key a library element keeps across versions. Made from the id of the author's row it was taken from (a name-based
// UUID, version 5), so every new snapshot of the same material gives the same row the same key without storing a map,
// and the author's ids can't be read back from it
public static class SourceKeys
{
    private static readonly Guid Namespace = new("3b8f6d2e-9c41-4f7a-b0d5-6e2a91c47f18");

    public static Guid FromOrigin(Guid originId)
    {
        Span<byte> name = stackalloc byte[32];
        Namespace.TryWriteBytes(name[..16], bigEndian: true, out _);
        originId.TryWriteBytes(name[16..], bigEndian: true, out _);

        Span<byte> hash = stackalloc byte[20];
        SHA1.HashData(name, hash);

        // RFC 9562: version 5 in the high nibble of byte 6, the variant in the top bits of byte 8
        hash[6] = (byte)((hash[6] & 0x0F) | 0x50);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);

        return new Guid(hash[..16], bigEndian: true);
    }
}
