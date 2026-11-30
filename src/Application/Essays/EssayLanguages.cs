using Application.Profile;

namespace Application.Essays;

// Languages an essay can be written in: the same codes as AI explanations ("de", "nb", "en-GB" ...)
public static class EssayLanguages
{
    public static bool IsKnown(string? code) => code is not null && ProfileLanguages.Explanation.ContainsKey(code);

    // Plain name the AI is told, e.g. "German"
    public static string? Name(string? code) =>
        code is not null && ProfileLanguages.Explanation.TryGetValue(code, out var name) ? name : null;

    // Names people type as their study language, in English or in the language itself
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["english"] = "en-GB", ["engelsk"] = "en-GB", ["англійська"] = "en-GB",
        ["norwegian"] = "nb", ["norwegian bokmål"] = "nb", ["norsk"] = "nb", ["bokmål"] = "nb", ["норвезька"] = "nb",
        ["german"] = "de", ["deutsch"] = "de", ["tysk"] = "de", ["німецька"] = "de",
        ["french"] = "fr", ["français"] = "fr", ["французька"] = "fr",
        ["spanish"] = "es", ["español"] = "es", ["іспанська"] = "es",
        ["italian"] = "it", ["italiano"] = "it", ["італійська"] = "it",
        ["polish"] = "pl", ["polski"] = "pl", ["польська"] = "pl",
        ["portuguese"] = "pt", ["português"] = "pt", ["португальська"] = "pt",
        ["swedish"] = "sv", ["svenska"] = "sv", ["шведська"] = "sv",
        ["danish"] = "da", ["dansk"] = "da", ["данська"] = "da",
        ["ukrainian"] = "uk", ["українська"] = "uk",
    };

    // The code of a study language as stored on the profile (a plain name); null when it is not one of ours
    public static string? FromName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var trimmed = name.Trim();
        if (IsKnown(trimmed)) return trimmed;
        return Names.TryGetValue(trimmed, out var code) ? code : null;
    }
}
