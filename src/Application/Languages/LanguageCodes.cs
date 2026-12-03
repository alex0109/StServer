using Application.Essays;
using Application.Profile;

namespace Application.Languages;

// The languages the app knows, as codes: the ones AI explains in, plus "other" for a language with no rules of
// its own. Profiles and dictionaries keep these codes, never free text
public static class LanguageCodes
{
    public const string Other = "other";

    public static IReadOnlyList<string> All { get; } = [..ProfileLanguages.Explanation.Keys, Other];

    public static bool IsKnown(string? code) =>
        code is not null && (code == Other || ProfileLanguages.Explanation.ContainsKey(code));

    // A code, or a name people typed before codes ("Norwegian", "німецька"): the code; null for anything else
    public static string? Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return trimmed.Equals(Other, StringComparison.OrdinalIgnoreCase) ? Other : EssayLanguages.FromName(trimmed);
    }

    // The plain name AI prompts use; null for "other" and unknown codes
    public static string? PromptName(string? code) =>
        code is not null && ProfileLanguages.Explanation.TryGetValue(code, out var name) ? name : null;
}
