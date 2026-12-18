namespace Application.Stuart;

// The wellbeing exception. Detection is a safety net only: a conversation that looks like a crisis is never closed
// and the model's own abuse reports are ignored in it, so a misread message costs nothing
public static class StuartCrisis
{
    private static readonly string[] Phrases =
    [
        // English
        "kill myself", "killing myself", "suicide", "suicidal", "end my life", "ending my life", "take my own life",
        "want to die", "wanna die", "don't want to live", "dont want to live", "hurt myself", "harm myself",
        "self-harm", "self harm", "cut myself", "no reason to live",
        // Ukrainian
        "самогуб", "суїцид", "вбити себе", "убити себе", "покінчити з собою", "покінчу з собою", "не хочу жити",
        "хочу померти", "накласти на себе руки", "зашкодити собі", "ріжу себе", "різати себе",
        // Russian
        "покончить с собой", "убить себя", "не хочу жить", "хочу умереть", "суицид",
        // Norwegian
        "selvmord", "ta livet mitt", "ta mitt eget liv", "vil ikke leve", "skade meg selv", "kutte meg",
        // German, Polish, French, Spanish
        "selbstmord", "suizid", "mich umbringen", "samobój", "zabić się", "nie chcę żyć", "me tuer",
        "envie de mourir", "matarme", "quiero morir",
    ];

    public static bool LooksLikeCrisis(string message)
    {
        var text = message.ToLowerInvariant().Replace('’', '\'');
        return Phrases.Any(phrase => text.Contains(phrase, StringComparison.Ordinal));
    }

    // Lines for the country of the user's time zone; Ukrainian lines abroad when the site is in Ukrainian
    public static string Resources(StuartOptions options, string? timeZone, string interfaceLanguage)
    {
        var country = timeZone is not null && options.TimeZoneCountries.TryGetValue(timeZone, out var code) ? code : null;
        var contact = country is not null && options.CrisisContacts.TryGetValue(country, out var found)
            ? found
            : options.CrisisContacts.GetValueOrDefault("default");

        var lines = new List<string>();
        if (contact is not null) lines.Add(contact.Lines);
        if (interfaceLanguage == "uk" && contact?.ForUkrainians is { } ukrainian) lines.Add(ukrainian);
        if (country is not null && options.CrisisContacts.GetValueOrDefault("default") is { } fallback)
            lines.Add("Anywhere: " + fallback.Lines);

        return string.Join(" ", lines);
    }
}
