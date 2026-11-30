namespace Application.Essays;

// The few words the server writes itself when it makes a material, a dictionary or a card from an essay, in the
// user's site language (uk, en-GB or nb)
public static class EssayLearningTexts
{
    private static readonly Dictionary<string, Dictionary<string, string>> LanguageNames = new()
    {
        ["uk"] = new() { ["de"] = "Німецька", ["nb"] = "Норвезька", ["en-GB"] = "Англійська", ["fr"] = "Французька", ["es"] = "Іспанська",
            ["it"] = "Італійська", ["pl"] = "Польська", ["pt"] = "Португальська", ["sv"] = "Шведська", ["da"] = "Данська", ["uk"] = "Українська" },
        ["en-GB"] = new() { ["de"] = "German", ["nb"] = "Norwegian", ["en-GB"] = "English", ["fr"] = "French", ["es"] = "Spanish",
            ["it"] = "Italian", ["pl"] = "Polish", ["pt"] = "Portuguese", ["sv"] = "Swedish", ["da"] = "Danish", ["uk"] = "Ukrainian" },
        ["nb"] = new() { ["de"] = "Tysk", ["nb"] = "Norsk", ["en-GB"] = "Engelsk", ["fr"] = "Fransk", ["es"] = "Spansk",
            ["it"] = "Italiensk", ["pl"] = "Polsk", ["pt"] = "Portugisisk", ["sv"] = "Svensk", ["da"] = "Dansk", ["uk"] = "Ukrainsk" },
    };

    private static string Site(string? language) => language is "en-GB" or "nb" ? language : "uk";

    public static string MaterialTitle(string? site, string essayLanguage)
    {
        var names = LanguageNames[Site(site)];
        var name = names.GetValueOrDefault(essayLanguage, essayLanguage);
        return Site(site) switch
        {
            "en-GB" => $"From my essays · {name}",
            "nb" => $"Fra essayene mine · {name}",
            _ => $"З моїх есе · {name}",
        };
    }

    public static string DictionaryTitle(string? site) => Site(site) switch
    {
        "en-GB" => "Words from my essays",
        "nb" => "Ord fra essayene mine",
        _ => "Слова з моїх есе",
    };

    // The front of a card: the wrong fragment, cut to fit the 100 characters a question title has
    public static string CardTitle(string? site, string original)
    {
        var (prefix, open, close) = Site(site) switch
        {
            "en-GB" => ("Fix the mistake: ", "“", "”"),
            "nb" => ("Rett feilen: ", "«", "»"),
            _ => ("Виправ помилку: ", "«", "»"),
        };
        var room = 100 - prefix.Length - open.Length - close.Length;
        var fragment = original.Trim().Replace('\n', ' ');
        if (fragment.Length > room) fragment = fragment[..(room - 1)].TrimEnd() + "…";
        return $"{prefix}{open}{fragment}{close}";
    }
}
