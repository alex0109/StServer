namespace Application.Stuart;

// Stuart, the study companion chat. Every threshold is here, so it can change without a release
public class StuartOptions
{
    public const string SectionName = "Stuart";

    public bool Enabled { get; set; } = true;

    // One request
    public int MaxInputChars { get; set; } = 1000;
    public int MaxOutputTokens { get; set; } = 1500;
    public int TimeoutSeconds { get; set; } = 60;
    // Model calls in one reply: the reply itself and the rounds after tool calls
    public int MaxModelCalls { get; set; } = 3;

    // One conversation, kept only in memory
    public int ConversationMinutes { get; set; } = 30;
    public int MaxTurns { get; set; } = 50;
    public int MaxWordCards { get; set; } = 20;

    // Strikes and what they lead to
    public int WarnAtStrikes { get; set; } = 2;
    public int CloseAtStrikes { get; set; } = 3;
    // What one reply of the model can add; only the server's own checks close a conversation at once
    public int MaxModelStrikesPerReply { get; set; } = 2;
    public int CooldownMinutes { get; set; } = 15;
    public int ClosuresBeforeBlock { get; set; } = 3;
    public int BlockHours { get; set; } = 24;
    public int SecurityEventDays { get; set; } = 90;

    // Stuart inviting the user to study: once a local day, in the daytime, never on a day a reminder went out
    public bool InitiativesEnabled { get; set; } = true;
    public int InitiativeFromHour { get; set; } = 9;
    public int InitiativeToHour { get; set; } = 21;
    public int InitiativeDismissalsBeforePause { get; set; } = 2;
    public int InitiativePauseDays { get; set; } = 5;
    // A conversation opened from the invitation within this time continues it
    public int InitiativeAnswerMinutes { get; set; } = 120;

    // Context the model gets about the user's study
    public int ContextMaterials { get; set; } = 20;
    public int ContextDictionariesPerMaterial { get; set; } = 5;
    public int MaterialTextChars { get; set; } = 6000;
    // The model may read a material by id itself; off: the material is chosen in the chat instead
    public bool MaterialSummaryTool { get; set; }

    // Crisis lines by country (ISO code); "default" is for every other country.
    // ForUkrainians is added when the site is in Ukrainian
    public Dictionary<string, CrisisContact> CrisisContacts { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["NO"] = new() { Lines = "Norway: emergency 113; Mental Helse helpline 116 123." },
        ["UA"] = new() { Lines = "Ukraine: 0800 100 102." },
        ["DE"] = new() { Lines = "Germany: 0800 111 0 111.", ForUkrainians = "Germany, help in Ukrainian: +49 800 000 26 00." },
        ["FR"] = new() { Lines = "France: 3114.", ForUkrainians = "France, help in Ukrainian: +33 805 080 466." },
        ["ES"] = new() { Lines = "Spain: 024.", ForUkrainians = "Spain, help in Ukrainian: +34 900 861 441." },
        ["PL"] = new() { Lines = "Poland: 116 123.", ForUkrainians = "Poland, help in Ukrainian: +48 800 088 141." },
        ["GB"] = new() { Lines = "United Kingdom: 116 123.", ForUkrainians = "United Kingdom, help in Ukrainian: +44 808 164 2432." },
        ["default"] = new() { Lines = "The local emergency number, and someone close: a friend, family member or someone you trust." },
    };

    // Time zones of the countries above; any other zone gets the default lines
    public Dictionary<string, string> TimeZoneCountries { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Europe/Oslo"] = "NO",
        ["Arctic/Longyearbyen"] = "NO",
        ["Europe/Kyiv"] = "UA",
        ["Europe/Kiev"] = "UA",
        ["Europe/Uzhgorod"] = "UA",
        ["Europe/Zaporozhye"] = "UA",
        ["Europe/Simferopol"] = "UA",
        ["Europe/Berlin"] = "DE",
        ["Europe/Busingen"] = "DE",
        ["Europe/Paris"] = "FR",
        ["Europe/Madrid"] = "ES",
        ["Atlantic/Canary"] = "ES",
        ["Africa/Ceuta"] = "ES",
        ["Europe/Warsaw"] = "PL",
        ["Europe/London"] = "GB",
    };
}

public class CrisisContact
{
    public string Lines { get; set; } = "";
    public string? ForUkrainians { get; set; }
}
