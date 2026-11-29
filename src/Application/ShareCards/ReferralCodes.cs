using System.Security.Cryptography;

namespace Application.ShareCards;

// Short codes for "join" links: easy to read aloud, no letters that look alike (0/O, 1/I/L)
public static class ReferralCodes
{
    public const int Length = 8;
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

    public static string New() => new(Enumerable.Range(0, Length)
        .Select(_ => Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)])
        .ToArray());

    public static string? Normalize(string? code)
    {
        var value = code?.Trim().ToUpperInvariant();
        return value is { Length: Length } && value.All(Alphabet.Contains) ? value : null;
    }
}
