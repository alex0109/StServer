using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Application.Exceptions;
using Domain.Entities;

namespace Application.Groups;

public static partial class GroupRules
{
    // 16 random bytes, URL-safe: 22 characters, 128 bits nobody guesses
    public static string NewInviteToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static bool LooksLikeToken(string? token) => token is { Length: 22 } && TokenPattern().IsMatch(token);

    // Shown to every member as text: trimmed, one space between words, no control characters
    public static string NormalizeName(string? value, string fallback)
    {
        var name = Spaces().Replace(Controls().Replace(value ?? "", ""), " ").Trim();
        if (name.Length == 0) name = Spaces().Replace(Controls().Replace(fallback, ""), " ").Trim();
        if (name.Length > StudyGroup.NameMaxLength) name = name[..StudyGroup.NameMaxLength].TrimEnd();

        return name.Length >= 2 ? name : throw new BadRequestException("A group name needs 2 to 40 characters");
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{22}$")]
    private static partial Regex TokenPattern();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"[\p{Cc}\p{Cf}]")]
    private static partial Regex Controls();
}
