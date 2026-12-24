namespace Application.SentenceDrills;

// Everyday situations to write a few sentences about. They are issued without AI, so they live here as a fixed
// set, grouped by level band. The prompt the learner sees is in their interface language (uk, en-GB or nb); the
// model is told the situation in English, so the check works for any study language. Add a language by adding its
// code to each Text map; add a situation by adding one Situation to the band. Nothing here is a real person
public static class SentenceSituations
{
    // One thing to write about: a stable key, the English the model is told, and the prompt per interface language
    public sealed record Situation(string Key, string Hint, IReadOnlyDictionary<string, string> Text);

    // Bands by level, so a beginner is not asked to argue and an advanced learner is not asked to list the shopping
    public enum Band { A1A2, B1B2, C1C2 }

    private static readonly Situation[] Beginner =
    [
        new("morning-routine", "the learner's usual morning routine", new Dictionary<string, string>
            { ["uk"] = "Опиши свій звичайний ранок.", ["en-GB"] = "Describe your usual morning.", ["nb"] = "Beskriv den vanlige morgenen din." }),
        new("my-family", "the learner's family", new Dictionary<string, string>
            { ["uk"] = "Розкажи про свою сім'ю.", ["en-GB"] = "Tell me about your family.", ["nb"] = "Fortell om familien din." }),
        new("groceries", "what the learner buys at the shop", new Dictionary<string, string>
            { ["uk"] = "Ти в магазині. Що ти купуєш?", ["en-GB"] = "You are at the shop. What are you buying?", ["nb"] = "Du er i butikken. Hva kjøper du?" }),
        new("weekend", "what the learner does at the weekend", new Dictionary<string, string>
            { ["uk"] = "Що ти робиш у вихідні?", ["en-GB"] = "What do you do at the weekend?", ["nb"] = "Hva gjør du i helgen?" }),
        new("my-room", "the learner's room", new Dictionary<string, string>
            { ["uk"] = "Опиши свою кімнату.", ["en-GB"] = "Describe your room.", ["nb"] = "Beskriv rommet ditt." }),
        new("ordering-food", "ordering food at a café", new Dictionary<string, string>
            { ["uk"] = "Замов їжу в кафе.", ["en-GB"] = "Order some food at a café.", ["nb"] = "Bestill mat på en kafé." }),
    ];

    private static readonly Situation[] Intermediate =
    [
        new("last-trip", "the learner's last trip", new Dictionary<string, string>
            { ["uk"] = "Розкажи про свою останню подорож.", ["en-GB"] = "Tell me about your last trip.", ["nb"] = "Fortell om din siste reise." }),
        new("hobby-opinion", "why the learner enjoys their hobby", new Dictionary<string, string>
            { ["uk"] = "Чому тобі подобається твоє хобі?", ["en-GB"] = "Why do you enjoy your hobby?", ["nb"] = "Hvorfor liker du hobbyen din?" }),
        new("change-town", "what the learner would change about their town", new Dictionary<string, string>
            { ["uk"] = "Що б ти змінив(-ла) у своєму місті?", ["en-GB"] = "What would you change about your town?", ["nb"] = "Hva ville du endret i byen din?" }),
        new("work-study-day", "the learner's work or study day", new Dictionary<string, string>
            { ["uk"] = "Опиши свій робочий або навчальний день.", ["en-GB"] = "Describe your work or study day.", ["nb"] = "Beskriv arbeids- eller studiedagen din." }),
        new("advice-friend", "advice the learner gives a friend", new Dictionary<string, string>
            { ["uk"] = "Другу потрібна порада. Що ти порадиш?", ["en-GB"] = "A friend needs advice. What do you suggest?", ["nb"] = "En venn trenger råd. Hva foreslår du?" }),
        new("next-year", "the learner's plans for next year", new Dictionary<string, string>
            { ["uk"] = "Які в тебе плани на наступний рік?", ["en-GB"] = "What are your plans for next year?", ["nb"] = "Hva er planene dine for neste år?" }),
    ];

    private static readonly Situation[] Advanced =
    [
        new("technology-society", "how technology is changing society", new Dictionary<string, string>
            { ["uk"] = "Як технології змінюють суспільство?", ["en-GB"] = "How is technology changing society?", ["nb"] = "Hvordan endrer teknologi samfunnet?" }),
        new("money-happiness", "whether the learner agrees that money cannot buy happiness", new Dictionary<string, string>
            { ["uk"] = "«Гроші не приносять щастя.» Ти згоден(-на)?", ["en-GB"] = "\"Money can't buy happiness.\" Do you agree?", ["nb"] = "«Penger gir ikke lykke.» Er du enig?" }),
        new("environment", "what each person can do for the environment", new Dictionary<string, string>
            { ["uk"] = "Що кожен може зробити для довкілля?", ["en-GB"] = "What can each person do for the environment?", ["nb"] = "Hva kan hver enkelt gjøre for miljøet?" }),
        new("remote-work", "the advantages and drawbacks of remote work", new Dictionary<string, string>
            { ["uk"] = "Переваги й недоліки віддаленої роботи.", ["en-GB"] = "The advantages and drawbacks of remote work.", ["nb"] = "Fordeler og ulemper med hjemmekontor." }),
        new("hardest-language", "the hardest part of learning a language", new Dictionary<string, string>
            { ["uk"] = "Що найважче у вивченні мови і чому?", ["en-GB"] = "What is the hardest part of learning a language, and why?", ["nb"] = "Hva er vanskeligst med å lære et språk, og hvorfor?" }),
        new("a-decision", "an important decision the learner once made", new Dictionary<string, string>
            { ["uk"] = "Опиши важливе рішення, яке ти колись ухвалив(-ла).", ["en-GB"] = "Describe an important decision you once made.", ["nb"] = "Beskriv en viktig beslutning du en gang tok." }),
    ];

    // The band for a measured level; an unknown level gets the gentlest set
    public static Band BandOf(string? level) => level switch
    {
        "B1" or "B2" => Band.B1B2,
        "C1" or "C2" => Band.C1C2,
        _ => Band.A1A2,
    };

    public static IReadOnlyList<Situation> For(Band band) => band switch
    {
        Band.B1B2 => Intermediate,
        Band.C1C2 => Advanced,
        _ => Beginner,
    };

    // The prompt in the learner's interface language; falls back to English, then to any text we have
    public static string Localized(Situation situation, string? site)
    {
        var code = site is "en-GB" or "nb" ? site : "uk";
        return situation.Text.TryGetValue(code, out var text) ? text
            : situation.Text.TryGetValue("en-GB", out var english) ? english
            : situation.Text.Values.First();
    }

    public static Situation? ByKey(string? key) =>
        key is null ? null : Beginner.Concat(Intermediate).Concat(Advanced).FirstOrDefault(x => x.Key == key);
}
