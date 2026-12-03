using System.Security.Cryptography;
using System.Text;

namespace Application.Telegram;

public static class TelegramTokens
{
    // 32 random bytes, URL-safe: 43 characters, within what "t.me/<bot>?start=" carries (64, A-Z a-z 0-9 _ -)
    public static string New() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static string Hash(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
