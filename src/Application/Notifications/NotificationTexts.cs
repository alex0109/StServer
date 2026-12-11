using System.Globalization;
using Application.DTOs.Notification;

using Domain.Utility.Group;

namespace Application.Notifications;

// Email texts in the languages of the site. In-app reminders are worded on the client
public static class NotificationTexts
{
    // Path is where the button leads in the app
    public record EmailText(string Subject, string Title, List<string> Lines, string Button, string Path = "/statistics");

    // Words and questions due today; the button opens the "Today" queue
    public static EmailText DailyReview(string language, DailyReviewData data)
    {
        var (words, questions, fresh) = (data.DueWords, data.DueQuestions, data.NewWords);

        return language switch
        {
            "uk" => new(
                $"📚 Сьогодні на тебе чекають {Due(language, words, questions)}",
                "Час повторити",
                [
                    $"Сьогодні час повторити {Due(language, words, questions)}"
                    + (fresh > 0 ? $", а ще є {fresh} {Uk(fresh, "нове слово", "нові слова", "нових слів")}." : "."),
                    Away(language, data.DaysAway) ?? "Кілька хвилин зараз — і вони залишаться в пам'яті на тижні.",
                ],
                "Повторити зараз",
                TodayPath),
            "nb" => new(
                $"📚 {Due(language, words, questions)} venter på deg i dag",
                "Tid for å repetere",
                [
                    $"I dag er det på tide å repetere {Due(language, words, questions)}"
                    + (fresh > 0 ? $", og {fresh} nye ord venter også." : "."),
                    Away(language, data.DaysAway) ?? "Noen minutter nå, og de sitter i minnet i ukevis.",
                ],
                "Repeter nå",
                TodayPath),
            _ => new(
                $"📚 {Due(language, words, questions)} {(words + questions == 1 ? "is" : "are")} waiting for you today",
                "Time to review",
                [
                    $"Today it's time to review {Due(language, words, questions)}"
                    + (fresh > 0 ? $", and {fresh} new {En(fresh, "word is", "words are")} waiting too." : "."),
                    Away(language, data.DaysAway) ?? "A few minutes now keeps them in your memory for weeks.",
                ],
                "Review now",
                TodayPath),
        };
    }

    private const string TodayPath = "/app";

    // What is due, as "3 слова і 2 питання"
    internal static string Due(string language, int words, int questions) => language switch
    {
        "uk" => Join(UkWords(words), UkQuestions(questions), " і "),
        "nb" => Join(words > 0 ? $"{words} ord" : null, questions > 0 ? $"{questions} spørsmål" : null, " og "),
        _ => Join(EnWords(words), EnQuestions(questions), " and "),
    };

    // Gentler or firmer after days away, never blaming: a day or two, a few days, a week or more
    internal static string? Away(string language, int days) => (language, days) switch
    {
        (_, <= 0) => null,
        ("uk", <= 2) => "Пропустив день чи два — нічого страшного. Кілька хвилин сьогодні, і ти знову в ритмі.",
        ("nb", <= 2) => "Gått glipp av en dag eller to? Ikke noe problem. Noen minutter i dag, så er du i gang igjen.",
        (_, <= 2) => "Missed a day or two? No problem. A few minutes today and you're back on track.",
        ("uk", <= 6) => "Кілька днів без повторень — і слова починають забуватися. П'ять хвилин зараз повернуть їх.",
        ("nb", <= 6) => "Noen dager uten repetisjon, og ordene begynner å glemmes. Fem minutter nå henter dem tilbake.",
        (_, <= 6) => "A few days without review and words start to fade. Five minutes now brings them back.",
        ("uk", _) => "Давно не бачились 👋 Почни з малого: одне коротке повторення сьогодні.",
        ("nb", _) => "Det er en stund siden 👋 Start i det små: én kort repetisjon i dag.",
        _ => "It's been a while 👋 Start small: one short review today.",
    };

    private static string? UkWords(int n) => n > 0 ? $"{n} {Uk(n, "слово", "слова", "слів")}" : null;
    private static string? UkQuestions(int n) => n > 0 ? $"{n} {Uk(n, "питання", "питання", "питань")}" : null;
    private static string? EnWords(int n) => n > 0 ? $"{n} {En(n, "word", "words")}" : null;
    private static string? EnQuestions(int n) => n > 0 ? $"{n} {En(n, "question", "questions")}" : null;

    private static string Join(string? first, string? second, string and) =>
        first is not null && second is not null ? $"{first}{and}{second}" : first ?? second ?? "";

    // The user's own streak, the groups that wait for them, or both. Without a streak of their own the message
    // is about the groups only
    public static EmailText StreakAtRisk(string language, StreakAtRiskData data)
    {
        var groups = data.Groups ?? [];
        var groupLines = groups.Select(x => WaitingLine(language, x)).ToList();

        if (data.StreakDays == 0 && groups.Count > 0)
        {
            return language switch
            {
                "uk" => new("👥 Група чекає на тебе сьогодні", "Група чекає",
                    [..groupLines, "Одного заняття досить, щоб спільна серія тривала."], "Повчитися зараз", GroupsPath(groups.Select(x => x.GroupId))),
                "nb" => new("👥 Gruppen venter på deg i dag", "Gruppen venter",
                    [..groupLines, "Én økt er nok til at den felles rekken fortsetter."], "Studer nå", GroupsPath(groups.Select(x => x.GroupId))),
                _ => new("👥 Your group is waiting for you today", "Your group is waiting",
                    [..groupLines, "One session is enough to keep the shared streak going."], "Study now", GroupsPath(groups.Select(x => x.GroupId))),
            };
        }

        return language switch
        {
            "uk" => new(
                $"🔥 Серія з {data.StreakDays} {Uk(data.StreakDays, "дня", "днів", "днів")} обірветься опівночі",
                "Серія під загрозою",
                [
                    "Сьогодні ще не було жодного заняття.",
                    "Однієї короткої сесії достатньо, щоб зберегти серію.",
                    ..groupLines,
                ],
                "Зберегти серію"),
            "nb" => new(
                $"🔥 Rekken din på {data.StreakDays} {(data.StreakDays == 1 ? "dag" : "dager")} slutter ved midnatt",
                "Rekken er i fare",
                [
                    "Du har ikke studert i dag ennå.",
                    "Én kort økt er nok til å holde rekken i live.",
                    ..groupLines,
                ],
                "Behold rekken"),
            _ => new(
                $"🔥 Your {data.StreakDays}-day streak ends at midnight",
                "Your streak is at risk",
                [
                    "You haven't studied today yet.",
                    "One short session is enough to keep the streak going.",
                    ..groupLines,
                ],
                "Keep the streak"),
        };
    }

    internal static string WaitingLine(string language, GroupWaitingData group) => language switch
    {
        "uk" => $"«{group.Name}»: сьогодні вже вчилися {group.Active} з {group.Expected}"
                + (group.Streak > 0 ? $", спільна серія {group.Streak} {Uk(group.Streak, "день", "дні", "днів")}" : ""),
        "nb" => $"«{group.Name}»: {group.Active} av {group.Expected} har studert i dag"
                + (group.Streak > 0 ? $", felles rekke {group.Streak} {(group.Streak == 1 ? "dag" : "dager")}" : ""),
        _ => $"\"{group.Name}\": {group.Active} of {group.Expected} studied today"
             + (group.Streak > 0 ? $", shared streak {group.Streak} {En(group.Streak, "day", "days")}" : ""),
    };

    // Yesterday in the user's groups: who joined, the shared streak, a move in the week's places
    public static EmailText GroupDigest(string language, GroupDigestData data)
    {
        var lines = DigestLines(language, data);
        var path = GroupsPath(data.Groups.Select(x => x.GroupId));
        return language switch
        {
            "uk" => new("👥 Учора у твоїх групах", "Учора в групах", lines, "Відкрити", path),
            "nb" => new("👥 I går i gruppene dine", "I går i gruppene", lines, "Åpne", path),
            _ => new("👥 Yesterday in your groups", "Yesterday in your groups", lines, "Open", path),
        };
    }

    // One line per group
    internal static List<string> DigestLines(string language, GroupDigestData data) =>
        data.Groups.Select(group =>
        {
            var parts = new List<string>();
            if (group.Joined.Count > 0)
                parts.Add(Pick(language, $"долучилися {string.Join(", ", group.Joined)}", $"nye medlemmer: {string.Join(", ", group.Joined)}",
                    $"joined: {string.Join(", ", group.Joined)}"));
            if (group.GroupStreakKept == true && group.GroupStreak is { } streak)
                parts.Add(Pick(language, $"спільна серія {streak} {Uk(streak, "день", "дні", "днів")} ✅",
                    $"felles rekke {streak} {(streak == 1 ? "dag" : "dager")} ✅", $"shared streak {streak} {En(streak, "day", "days")} ✅"));
            if (group.GroupStreakKept == false)
                parts.Add(Pick(language, "учора вчилися не всі, спільна серія почнеться знову", "ikke alle studerte i går, den felles rekken starter på nytt",
                    "not everyone studied yesterday, the shared streak starts again"));
            if (group.Rank is { } rank && group.RankChange is { } change)
                parts.Add(Pick(language, $"тепер ти на {rank} місці ({Arrow(change)})", $"du er nå på plass {rank} ({Arrow(change)})",
                    $"you're now in place {rank} ({Arrow(change)})"));
            return $"«{group.Name}»: {string.Join("; ", parts)}";
        }).ToList();

    // Monday: last week's places in every group, one message
    public static EmailText WeeklyRanking(string language, WeeklyRankingData data)
    {
        var lines = RankingLines(language, data);
        var path = GroupsPath(data.Groups.Select(x => x.GroupId));
        return language switch
        {
            "uk" => new("🏆 Підсумки тижня у твоїх групах", "Підсумки тижня", [..lines, "Новий тиждень уже почався, рахунок з нуля."], "Відкрити", path),
            "nb" => new("🏆 Ukens resultater i gruppene dine", "Ukens resultater", [..lines, "En ny uke har begynt, alle starter på null."], "Åpne", path),
            _ => new("🏆 Last week in your groups", "Last week", [..lines, "A new week has begun, everyone starts from zero."], "Open", path),
        };
    }

    // The user's place in each group
    internal static List<string> RankingLines(string language, WeeklyRankingData data) =>
        data.Groups.Select(group => language switch
        {
            "uk" => $"«{group.Name}»: {group.Rank} місце з {group.Members}, {group.Points} {Uk(group.Points, "бал", "бали", "балів")}"
                    + (group.Leader is null ? ", перше місце твоє 🎉" : $", перше місце — {group.Leader}"),
            "nb" => $"«{group.Name}»: plass {group.Rank} av {group.Members}, {group.Points} poeng"
                    + (group.Leader is null ? ", førsteplassen er din 🎉" : $", førsteplass: {group.Leader}"),
            _ => $"\"{group.Name}\": place {group.Rank} of {group.Members}, {group.Points} {En(group.Points, "point", "points")}"
                 + (group.Leader is null ? ", first place is yours 🎉" : $", first place: {group.Leader}"),
        }).ToList();

    public static string NudgeText(string language, NudgePhrase phrase) => (language, phrase) switch
    {
        ("uk", NudgePhrase.GroupWaits) => "Група чекає на тебе 🔥",
        ("uk", NudgePhrase.FiveMinutes) => "П'ять хвилин — і день зараховано 💪",
        ("uk", _) => "Сьогодні ще не було заняття? 👀",
        ("nb", NudgePhrase.GroupWaits) => "Gruppen venter på deg 🔥",
        ("nb", NudgePhrase.FiveMinutes) => "Fem minutter, så teller dagen 💪",
        ("nb", _) => "Ikke studert i dag ennå? 👀",
        (_, NudgePhrase.GroupWaits) => "The group is waiting for you 🔥",
        (_, NudgePhrase.FiveMinutes) => "Five minutes and today counts 💪",
        _ => "No study yet today? 👀",
    };

    // A phrase from another member: who, from which group, and the phrase itself
    public static EmailText Nudge(string language, NudgeData data)
    {
        var phrase = NudgeText(language, data.Phrase);
        return language switch
        {
            "uk" => new($"👀 {data.From}: {phrase}", "Тебе підштовхнули", [$"{data.From} з групи «{data.GroupName}»: {phrase}"],
                "Відкрити групу", $"/groups/{data.GroupId}"),
            "nb" => new($"👀 {data.From}: {phrase}", "En liten dytt", [$"{data.From} fra gruppen «{data.GroupName}»: {phrase}"],
                "Åpne gruppen", $"/groups/{data.GroupId}"),
            _ => new($"👀 {data.From}: {phrase}", "A nudge for you", [$"{data.From} from \"{data.GroupName}\": {phrase}"],
                "Open the group", $"/groups/{data.GroupId}"),
        };
    }

    // One group opens its page; several open "Today", where all of them are listed
    private static string GroupsPath(IEnumerable<Guid> groups)
    {
        var ids = groups.Distinct().ToList();
        return ids.Count == 1 ? $"/groups/{ids[0]}" : TodayPath;
    }

    private static string Arrow(int change) => change > 0 ? $"↑{change}" : $"↓{-change}";

    private static string Pick(string language, string uk, string nb, string en) => language switch
    {
        "uk" => uk,
        "nb" => nb,
        _ => en,
    };

    public static EmailText WeeklyDigest(string language, WeeklyDigestData data) => language switch
    {
        "uk" => new("📊 Твій тиждень у Studytracker", "Підсумки тижня", WeekLines(language, data), "Переглянути статистику"),
        "nb" => new("📊 Uka di i Studytracker", "Ukens oppsummering", WeekLines(language, data), "Se statistikk"),
        _ => new("📊 Your week in Studytracker", "Your week in review", WeekLines(language, data), "See statistics"),
    };

    // The week in numbers
    internal static List<string> WeekLines(string language, WeeklyDigestData data)
    {
        var topics = string.Join(", ", data.WeakestTopics.Select(x => $"{x.Name} ({Format(x.Accuracy)}%)"));

        return language switch
        {
            "uk" => Lines(
                $"Днів із навчанням: {data.StudyDays} з 7",
                $"Серія: {data.StreakDays} {Uk(data.StreakDays, "день", "дні", "днів")} поспіль",
                data.Accuracy is null ? null : $"Відповідей: {data.Answers}, точність {Format(data.Accuracy.Value)}%",
                data.Reviews > 0 ? $"Повторено карток: {data.Reviews}" : null,
                topics.Length > 0 ? $"Варто підтягнути: {topics}" : null),
            "nb" => Lines(
                $"Dager med studier: {data.StudyDays} av 7",
                $"Rekke: {data.StreakDays} {(data.StreakDays == 1 ? "dag" : "dager")} på rad",
                data.Accuracy is null ? null : $"Svar: {data.Answers}, treffsikkerhet {Format(data.Accuracy.Value)} %",
                data.Reviews > 0 ? $"Repeterte kort: {data.Reviews}" : null,
                topics.Length > 0 ? $"Verdt å øve mer på: {topics}" : null),
            _ => Lines(
                $"Days with study: {data.StudyDays} of 7",
                $"Streak: {data.StreakDays} {En(data.StreakDays, "day", "days")} in a row",
                data.Accuracy is null ? null : $"Answers: {data.Answers}, accuracy {Format(data.Accuracy.Value)}%",
                data.Reviews > 0 ? $"Flashcards reviewed: {data.Reviews}" : null,
                topics.Length > 0 ? $"Worth more practice: {topics}" : null),
        };
    }

    // Where reminders are switched on and off: the account page
    public const string SettingsPath = "/account#reminders";

    public static string Footer(string language) => language switch
    {
        "uk" => "Цей лист надіслано, бо в Studytracker увімкнено нагадування на пошту. Вимкнути їх можна в налаштуваннях акаунта.",
        "nb" => "Du får denne e-posten fordi påminnelser på e-post er slått på i Studytracker. Du kan slå dem av i kontoinnstillingene.",
        _ => "You get this email because email reminders are on in Studytracker. You can turn them off in your account settings.",
    };

    public static string ManageLink(string language) => language switch
    {
        "uk" => "Керувати нагадуваннями",
        "nb" => "Administrer påminnelser",
        _ => "Manage reminders",
    };

    private static List<string> Lines(params string?[] lines) => lines.OfType<string>().ToList();

    private static string Format(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);

    internal static string En(int count, string one, string many) => count == 1 ? one : many;

    // Ukrainian has three plural forms: 1 слово, 2 слова, 5 слів
    internal static string Uk(int count, string one, string few, string many)
    {
        var lastTwo = count % 100;
        var last = count % 10;

        if (lastTwo is >= 11 and <= 14) return many;
        return last switch
        {
            1 => one,
            >= 2 and <= 4 => few,
            _ => many,
        };
    }
}
