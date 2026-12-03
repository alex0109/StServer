namespace Application.Languages;

// What a language changes in checking a typed word: letters that count as the same (ß and ss in German),
// whether nouns are written with a capital, and its articles. A language without rules here gets none:
// the general check still works, only without them
public sealed record LanguageRule(
    string Code,
    IReadOnlyList<(string A, string B)> Equivalents,
    bool CapitalizedNouns,
    IReadOnlySet<string> Articles);

public static class LanguageRules
{
    private static readonly HashSet<string> NoArticles = [];

    private static readonly Dictionary<string, LanguageRule> Rules = new()
    {
        ["de"] = new("de", [("ß", "ss")], true,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "der", "die", "das", "den", "dem", "des", "ein", "eine" }),
        ["nb"] = new("nb", [], false, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "en", "ei", "et" }),
        ["da"] = new("da", [], false, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "en", "et" }),
        ["sv"] = new("sv", [], false, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "en", "ett" }),
        ["fr"] = new("fr", [], false,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "le", "la", "les", "l'", "un", "une" }),
        ["es"] = new("es", [], false,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "el", "la", "los", "las", "un", "una" }),
        ["it"] = new("it", [], false,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "il", "lo", "la", "i", "gli", "le", "l'", "un", "una", "uno" }),
        ["pt"] = new("pt", [], false,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "o", "a", "os", "as", "um", "uma" }),
        ["en-GB"] = new("en-GB", [], false, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "the", "a", "an", "to" }),
        ["pl"] = new("pl", [], false, NoArticles),
        ["uk"] = new("uk", [], false, NoArticles),
    };

    // Null for no language or "other": the check works without language rules
    public static LanguageRule? For(string? code) => code is not null && Rules.TryGetValue(code, out var rule) ? rule : null;
}
