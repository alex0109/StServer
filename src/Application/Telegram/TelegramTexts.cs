using System.Text.Json;
using Application.DTOs.Notification;
using Application.DTOs.Statistics;
using Domain.Utility.Notification;

namespace Application.Telegram;

// What the bot says, in the user's interface language (uk, nb, en-GB). Plain text, no markup
public static class TelegramTexts
{
    public const string SettingsPath = "/account#reminders";
    public const string TodayPath = "/app";

    // Enums come as names or numbers, whichever the reminder was saved with
    private static readonly JsonSerializerOptions DataJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    // Telegram's own language code of a chat that isn't linked yet
    public static string LanguageOf(string? telegramCode) => telegramCode?.ToLowerInvariant() switch
    {
        "uk" => "uk",
        "nb" or "no" or "nn" => "nb",
        _ => "en-GB",
    };

    public static TelegramMessage Welcome(string language, string appUrl) => new(
        Pick(language,
            "Привіт! Я бот Studytracker 👋\nНадсилатиму нагадування про повторення та серію днів.\n\nЩоб підключитися, відкрий налаштування нагадувань на сайті й натисни «Підключити Telegram».",
            "Hei! Jeg er Studytracker-boten 👋\nJeg sender påminnelser om repetisjon og rekken din.\n\nFor å koble til: åpne påminnelsene på nettstedet og trykk «Koble til Telegram».",
            "Hi! I'm the Studytracker bot 👋\nI'll send you reminders to review and keep your streak.\n\nTo connect, open the reminder settings on the site and press \"Connect Telegram\"."),
        SettingsButton(language, appUrl));

    public static TelegramMessage Linked(string language, string appUrl) => new(
        Pick(language,
            "Готово, Telegram підключено ✅\nНагадування приходитимуть сюди. Які саме, можна змінити в налаштуваннях.\n\n" + Commands("uk"),
            "Ferdig, Telegram er koblet til ✅\nPåminnelsene kommer hit. Hvilke kan du endre i innstillingene.\n\n" + Commands("nb"),
            "Done, Telegram is connected ✅\nReminders will come here. You can choose which ones in the settings.\n\n" + Commands("en-GB")),
        SettingsButton(language, appUrl));

    public static TelegramMessage AlreadyLinked(string language, string appUrl) => new(
        Pick(language,
            "Telegram уже підключено ✅\n\n" + Commands("uk"),
            "Telegram er allerede koblet til ✅\n\n" + Commands("nb"),
            "Telegram is already connected ✅\n\n" + Commands("en-GB")),
        SettingsButton(language, appUrl));

    public static TelegramMessage LinkExpired(string language, string appUrl) => new(
        Pick(language,
            "Це посилання вже не працює. Створи нове в налаштуваннях нагадувань на сайті.",
            "Denne lenken virker ikke lenger. Lag en ny i påminnelsesinnstillingene på nettstedet.",
            "This link doesn't work any more. Make a new one in the reminder settings on the site."),
        SettingsButton(language, appUrl));

    // The chat is another account's; the button carries the token's id, checked again when pressed
    public static TelegramMessage ChatTaken(string language, Guid tokenId) => new(
        Pick(language,
            "Цей Telegram уже підключено до іншого акаунта Studytracker.\nПеренести його на акаунт, з якого ти щойно відкрив посилання? Попередній акаунт перестане отримувати нагадування.",
            "Denne Telegram-kontoen er allerede koblet til en annen Studytracker-konto.\nFlytte den til kontoen du nettopp åpnet lenken fra? Den forrige kontoen får ikke lenger påminnelser.",
            "This Telegram is already connected to another Studytracker account.\nMove it to the account you just opened the link from? The other account will stop getting reminders."),
        new TelegramButton(Pick(language, "Перенести сюди", "Flytt hit", "Move here"), CallbackData: MoveData(tokenId)));

    public static TelegramMessage NotLinked(string language, string appUrl) => new(
        Pick(language,
            "Telegram ще не підключено. Відкрий налаштування нагадувань на сайті й натисни «Підключити Telegram».",
            "Telegram er ikke koblet til ennå. Åpne påminnelsene på nettstedet og trykk «Koble til Telegram».",
            "Telegram isn't connected yet. Open the reminder settings on the site and press \"Connect Telegram\"."),
        SettingsButton(language, appUrl));

    public static TelegramMessage Stopped(string language, string appUrl) => new(
        Pick(language,
            "Telegram відключено, нагадування сюди більше не приходитимуть. Підключити знову можна в налаштуваннях.",
            "Telegram er koblet fra, påminnelser kommer ikke hit lenger. Du kan koble til igjen i innstillingene.",
            "Telegram is disconnected, reminders won't come here any more. You can connect again in the settings."),
        SettingsButton(language, appUrl));

    public static TelegramMessage Settings(string language, string appUrl) => new(
        Pick(language,
            "Які нагадування надсилати і о котрій, обирається на сайті.",
            "Hvilke påminnelser du får og når, velger du på nettstedet.",
            "Which reminders you get and when is chosen on the site."),
        SettingsButton(language, appUrl));

    public static TelegramMessage Help(string language) => new(Commands(language));

    public static TelegramMessage Today(string language, string appUrl, TodayDto today)
    {
        var due = today.DueWords + today.DueQuestions;
        var lines = new List<string>();

        if (due == 0)
        {
            lines.Add(Pick(language, "На сьогодні все повторено 🎉", "Alt er repetert for i dag 🎉", "Everything is reviewed for today 🎉"));
        }
        else
        {
            lines.Add(Pick(language,
                $"📚 На сьогодні: {Join(UkWords(today.DueWords), UkQuestions(today.DueQuestions), " і ")}.",
                $"📚 I dag: {Join(today.DueWords > 0 ? $"{today.DueWords} ord" : null, today.DueQuestions > 0 ? $"{today.DueQuestions} spørsmål" : null, " og ")}.",
                $"📚 For today: {Join(EnWords(today.DueWords), EnQuestions(today.DueQuestions), " and ")}."));
        }

        if (today.StudiedToday)
        {
            lines.Add(Pick(language, "Сьогодні ти вже вчився ✅", "Du har allerede studert i dag ✅", "You've already studied today ✅"));
        }
        else if (today.StreakDays > 0)
        {
            lines.Add(Pick(language,
                $"🔥 Серія: {today.StreakDays} {Uk(today.StreakDays, "день", "дні", "днів")}. Одне заняття сьогодні збереже її.",
                $"🔥 Rekke: {today.StreakDays} {(today.StreakDays == 1 ? "dag" : "dager")}. Én økt i dag holder den i live.",
                $"🔥 Streak: {today.StreakDays} {En(today.StreakDays, "day", "days")}. One session today keeps it going."));
        }

        return new TelegramMessage(string.Join("\n", lines), TodayButton(language, appUrl));
    }

    public static TelegramMessage Streak(string language, string appUrl, StudyStreakDto streak, IReadOnlyList<Interfaces.GroupStreakLine>? groups = null)
    {
        var text = streak.CurrentStreakDays == 0
            ? Pick(language,
                "Серії поки немає. Одне заняття сьогодні — і вона почнеться.",
                "Ingen rekke ennå. Én økt i dag, så er den i gang.",
                "No streak yet. One session today starts it.")
            : Pick(language,
                $"🔥 Серія: {streak.CurrentStreakDays} {Uk(streak.CurrentStreakDays, "день", "дні", "днів")} поспіль. Найдовша: {streak.LongestStreakDays}.",
                $"🔥 Rekke: {streak.CurrentStreakDays} {(streak.CurrentStreakDays == 1 ? "dag" : "dager")} på rad. Lengste: {streak.LongestStreakDays}.",
                $"🔥 Streak: {streak.CurrentStreakDays} {En(streak.CurrentStreakDays, "day", "days")} in a row. Longest: {streak.LongestStreakDays}.");

        if (streak.CurrentStreakDays > 0)
        {
            text += "\n" + (streak.StudiedToday
                ? Pick(language, "Сьогодні вже зараховано ✅", "I dag er allerede telt med ✅", "Today already counts ✅")
                : Pick(language, "Сьогодні ще не було заняття.", "Du har ikke studert i dag ennå.", "You haven't studied today yet."));
        }

        foreach (var group in groups ?? [])
        {
            text += "\n" + (group.Collective
                ? Pick(language,
                    $"👥 «{group.Name}»: спільна серія {group.Streak} {Uk(group.Streak, "день", "дні", "днів")}, сьогодні вчилися {group.Active} з {group.Expected}",
                    $"👥 «{group.Name}»: felles rekke {group.Streak} {(group.Streak == 1 ? "dag" : "dager")}, {group.Active} av {group.Expected} har studert i dag",
                    $"👥 \"{group.Name}\": shared streak {group.Streak} {En(group.Streak, "day", "days")}, {group.Active} of {group.Expected} studied today")
                : Pick(language,
                    $"👥 «{group.Name}»: твоя серія тут {group.Streak} {Uk(group.Streak, "день", "дні", "днів")}" + (group.StudiedToday ? " ✅" : ""),
                    $"👥 «{group.Name}»: rekken din her {group.Streak} {(group.Streak == 1 ? "dag" : "dager")}" + (group.StudiedToday ? " ✅" : ""),
                    $"👥 \"{group.Name}\": your streak here {group.Streak} {En(group.Streak, "day", "days")}" + (group.StudiedToday ? " ✅" : "")));
        }

        return new TelegramMessage(text, TodayButton(language, appUrl));
    }

    // Kinds that talk about groups: what they say is checked against the user's groups right before sending
    public static bool IsAboutGroups(NotificationType type) =>
        type is NotificationType.GroupDigest or NotificationType.WeeklyRanking or NotificationType.StreakAtRisk or NotificationType.Nudge;

    public const string NudgesOffData = "nudges:off";

    public static TelegramMessage NudgesTurnedOff(string language, string appUrl) => new(
        Pick(language,
            "Підштовхування від учасників груп вимкнено. Увімкнути знову можна в налаштуваннях нагадувань.",
            "Dytt fra gruppemedlemmer er slått av. Du kan slå dem på igjen i påminnelsesinnstillingene.",
            "Nudges from group members are off. You can turn them on again in the reminder settings."),
        SettingsButton(language, appUrl));

    // A reminder of the feed: the facts the email has, in one of several voices (TelegramReminderTexts). Without
    // a turn it speaks in the email's own words. Null for a type Telegram doesn't send, or when nothing is left
    // once groups the user left or that ended are taken out (activeGroups)
    public static TelegramMessage? FromNotification(
        string language, string appUrl, NotificationType type, JsonDocument data, IReadOnlySet<Guid>? activeGroups = null,
        ReminderTurn? turn = null)
    {
        bool Keep(Guid groupId) => activeGroups is null || activeGroups.Contains(groupId);
        int Voice(int count) => turn is { } at ? TelegramVoice.Pick(at, type, count) : 0;

        // A nudge has its own two buttons: the group, and a way to stop nudges right from the message
        if (type == NotificationType.Nudge)
        {
            if (Read<NudgeData>(data) is not { } nudge || !Keep(nudge.GroupId)) return null;
            var words = TelegramReminderTexts.Nudge(language, nudge, Voice(TelegramReminderTexts.NudgeVoices));
            return new TelegramMessage(words.Text,
            [
                new TelegramButton(words.Button, Url(appUrl, words.Path)),
                new TelegramButton(Pick(language, "Не підштовхувати мене", "Ikke dytt meg", "No more nudges"), CallbackData: NudgesOffData),
            ]);
        }

        TelegramReminderTexts.Reminder? text = type switch
        {
            NotificationType.DailyReview => Read<DailyReviewData>(data) is { } review
                ? TelegramReminderTexts.DailyReview(language, review, Voice(TelegramReminderTexts.DailyReviewVoices))
                : null,
            NotificationType.StreakAtRisk => Read<StreakAtRiskData>(data) is { } streak
                                             && (streak with { Groups = streak.Groups?.Where(x => Keep(x.GroupId)).ToList() }) is var kept
                                             && (kept.StreakDays > 0 || kept.Groups is { Count: > 0 })
                ? TelegramReminderTexts.StreakAtRisk(language, kept, Voice(TelegramReminderTexts.StreakAtRiskVoices))
                : null,
            NotificationType.WeeklyDigest => Read<WeeklyDigestData>(data) is { } week
                ? TelegramReminderTexts.WeeklyDigest(language, week, Voice(TelegramReminderTexts.WeeklyDigestVoices))
                : null,
            NotificationType.GroupDigest => Read<GroupDigestData>(data) is { } digest
                                            && digest.Groups.Where(x => Keep(x.GroupId)).ToList() is { Count: > 0 } groups
                ? TelegramReminderTexts.GroupDigest(language, new GroupDigestData(groups), Voice(TelegramReminderTexts.GroupDigestVoices))
                : null,
            NotificationType.WeeklyRanking => Read<WeeklyRankingData>(data) is { } ranking
                                              && ranking.Groups.Where(x => Keep(x.GroupId)).ToList() is { Count: > 0 } places
                ? TelegramReminderTexts.WeeklyRanking(language, ranking with { Groups = places }, Voice(TelegramReminderTexts.WeeklyRankingVoices))
                : null,
            _ => null,
        };
        if (text is null) return null;

        return new TelegramMessage(text.Text, new TelegramButton(text.Button, Url(appUrl, text.Path)));
    }

    public static string MoveData(Guid tokenId) => $"move:{tokenId:N}";

    public static Guid? MoveTokenId(string? data) =>
        data is not null && data.StartsWith("move:", StringComparison.Ordinal) && Guid.TryParseExact(data[5..], "N", out var id)
            ? id
            : null;

    private static string Commands(string language) => Pick(language,
        "/today — що на сьогодні\n/streak — твоя серія\n/settings — налаштування\n/stop — відключити Telegram",
        "/today — hva som venter i dag\n/streak — rekken din\n/settings — innstillinger\n/stop — koble fra Telegram",
        "/today — what's due today\n/streak — your streak\n/settings — settings\n/stop — disconnect Telegram");

    private static TelegramButton SettingsButton(string language, string appUrl) =>
        new(Pick(language, "Відкрити налаштування", "Åpne innstillinger", "Open settings"), Url(appUrl, SettingsPath));

    private static TelegramButton TodayButton(string language, string appUrl) =>
        new(Pick(language, "Відкрити «Сьогодні»", "Åpne «I dag»", "Open Today"), Url(appUrl, TodayPath));

    private static string Url(string appUrl, string path) => $"{appUrl.TrimEnd('/')}{path}";

    private static T? Read<T>(JsonDocument data) where T : class
    {
        try
        {
            return data.Deserialize<T>(DataJson);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string Pick(string language, string uk, string nb, string en) => language switch
    {
        "uk" => uk,
        "nb" => nb,
        _ => en,
    };

    private static string? UkWords(int n) => n > 0 ? $"{n} {Uk(n, "слово", "слова", "слів")}" : null;
    private static string? UkQuestions(int n) => n > 0 ? $"{n} {Uk(n, "питання", "питання", "питань")}" : null;
    private static string? EnWords(int n) => n > 0 ? $"{n} {En(n, "word", "words")}" : null;
    private static string? EnQuestions(int n) => n > 0 ? $"{n} {En(n, "question", "questions")}" : null;

    private static string Join(string? first, string? second, string and) =>
        first is not null && second is not null ? $"{first}{and}{second}" : first ?? second ?? "";

    private static string En(int count, string one, string many) => count == 1 ? one : many;

    private static string Uk(int count, string one, string few, string many)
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
