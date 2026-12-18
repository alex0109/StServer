using Application.DTOs.Notification;
using Application.Notifications;

namespace Application.Telegram;

// Reminders as the bot says them. Voice 0 is the email's own words; the others tell the same facts warmer, with a
// joke or a little drama, so a daily message doesn't read the same every day. The facts (numbers, names, groups)
// come from NotificationTexts and are in every voice; only the words around them change
public static class TelegramReminderTexts
{
    public sealed record Reminder(string Headline, IReadOnlyList<string> Lines, string Button, string Path)
    {
        public string Text => $"{Headline}\n\n{string.Join("\n", Lines)}";
    }

    // Voices of each kind, the email's own included. Every language has as many
    public static int DailyReviewVoices => 1 + DailyVoices("en-GB").Length;
    public static int StreakAtRiskVoices => 1 + StreakVoices("en-GB").Length;
    public static int WeeklyDigestVoices => 1 + WeekVoices("en-GB").Length;
    public static int GroupDigestVoices => 1 + DigestVoices("en-GB").Length;
    public static int WeeklyRankingVoices => 1 + RankingVoices("en-GB").Length;
    public static int NudgeVoices => 1 + NudgeVoicesOf("en-GB").Length;

    public static Reminder DailyReview(string language, DailyReviewData data, int voice)
    {
        var email = NotificationTexts.DailyReview(language, data);
        var index = Index(voice, DailyReviewVoices);
        if (index == 0) return Of(email);

        var said = DailyVoices(language)[index - 1];
        // After days away the "been away" words replace the closing: they set the tone by how long it was
        return new Reminder(
            said.Headline(NotificationTexts.Due(language, data.DueWords, data.DueQuestions)),
            Lines(said.Line, Fresh(language, data.NewWords), NotificationTexts.Away(language, data.DaysAway) ?? said.Closing),
            email.Button,
            email.Path);
    }

    // The user's own streak, with the groups that wait for them under it; or only the groups
    public static Reminder StreakAtRisk(string language, StreakAtRiskData data, int voice)
    {
        var email = NotificationTexts.StreakAtRisk(language, data);
        var index = Index(voice, StreakAtRiskVoices);
        if (index == 0) return Of(email);

        var groups = (data.Groups ?? []).Select(x => NotificationTexts.WaitingLine(language, x)).ToList();
        if (data.StreakDays == 0 && groups.Count > 0)
        {
            var waiting = GroupsWaitingVoices(language)[index - 1];
            return new Reminder(waiting.Headline, [..groups, waiting.Closing!], email.Button, email.Path);
        }

        var said = StreakVoices(language)[index - 1];
        return new Reminder(said.Headline(data.StreakDays), [said.Line, said.Closing, ..groups], email.Button, email.Path);
    }

    public static Reminder WeeklyDigest(string language, WeeklyDigestData data, int voice) =>
        Framed(NotificationTexts.WeeklyDigest(language, data), NotificationTexts.WeekLines(language, data),
            WeekVoices(language), Index(voice, WeeklyDigestVoices));

    public static Reminder GroupDigest(string language, GroupDigestData data, int voice) =>
        Framed(NotificationTexts.GroupDigest(language, data), NotificationTexts.DigestLines(language, data),
            DigestVoices(language), Index(voice, GroupDigestVoices));

    public static Reminder WeeklyRanking(string language, WeeklyRankingData data, int voice) =>
        Framed(NotificationTexts.WeeklyRanking(language, data), NotificationTexts.RankingLines(language, data),
            RankingVoices(language), Index(voice, WeeklyRankingVoices));

    // Who, from which group, and the phrase they chose: the phrase itself is never reworded
    public static Reminder Nudge(string language, NudgeData data, int voice)
    {
        var email = NotificationTexts.Nudge(language, data);
        var index = Index(voice, NudgeVoices);
        if (index == 0) return Of(email);

        var said = NudgeVoicesOf(language)[index - 1];
        var phrase = NotificationTexts.NudgeText(language, data.Phrase);
        return new Reminder(said.Headline(data.From), [said.Line(data.From, data.GroupName, phrase)], email.Button, email.Path);
    }

    private static Reminder Of(NotificationTexts.EmailText email) => new(email.Subject, email.Lines, email.Button, email.Path);

    // The facts in the middle, a headline above and maybe a closing word under them
    private static Reminder Framed(NotificationTexts.EmailText email, List<string> facts, Frame[] voices, int index)
    {
        if (index == 0) return Of(email);
        var said = voices[index - 1];
        return new Reminder(said.Headline, [..facts, ..Lines(said.Closing)], email.Button, email.Path);
    }

    private static int Index(int voice, int count) => (voice % count + count) % count;

    private static List<string> Lines(params string?[] lines) => lines.OfType<string>().ToList();

    private static string? Fresh(string language, int fresh) => fresh <= 0 ? null : language switch
    {
        "uk" => $"Плюс {fresh} {NotificationTexts.Uk(fresh, "нове слово", "нові слова", "нових слів")} для знайомства ✨",
        "nb" => $"Pluss {fresh} {(fresh == 1 ? "nytt ord" : "nye ord")} å bli kjent med ✨",
        _ => $"Plus {fresh} new {NotificationTexts.En(fresh, "word", "words")} to get to know ✨",
    };

    // 5 днів; з 5 днів
    private static string UkDays(int n) => $"{n} {NotificationTexts.Uk(n, "день", "дні", "днів")}";
    private static string UkOfDays(int n) => $"{n} {NotificationTexts.Uk(n, "дня", "днів", "днів")}";
    private static string NbDays(int n) => $"{n} {(n == 1 ? "dag" : "dager")}";
    private static string EnDays(int n) => $"{n} {NotificationTexts.En(n, "day", "days")}";

    // Headline about what is due, a line, and a closing word
    private sealed record Daily(Func<string, string> Headline, string Line, string Closing);
    private sealed record Streak(Func<int, string> Headline, string Line, string Closing);
    private sealed record Frame(string Headline, string? Closing = null);
    private sealed record Nudging(Func<string, string> Headline, Func<string, string, string, string> Line);

    private static Daily[] DailyVoices(string language) => language switch
    {
        "uk" => UkDaily,
        "nb" => NbDaily,
        _ => EnDaily,
    };

    private static readonly Daily[] UkDaily =
    [
        new(due => $"🚪 Тук-тук! Studytracker приніс тобі {due}", "Усе вже чекає в «Сьогодні», лишилося тільки відкрити.", "Кілька хвилин — і день зараховано ✅"),
        new(due => $"🎭 Драма дня: {due} досі не повторено", "Пам'ять — штука ревнива: не навідаєшся сьогодні, і щось тихенько вислизне 🫣",
            "Врятуй ситуацію за п'ять хвилин 💪"),
        new(due => $"💪 Розминка на сьогодні: {due}", "Коротко, по ділу й без поспіху — саме так пам'ять і тренується.", "Ти це вмієш. Погнали! 🚀"),
        new(due => $"☕ Чай, плед і {due}", "Ідеальний момент для короткого повторення, навіть якщо день шалений.", "Завтра пам'ять скаже тобі «дякую» 🧠"),
        new(due => $"📬 Тобі посилка: {due}", "Доставка безкоштовна, розпакування — кілька хвилин.", "Відкривай, поки свіженька 🎁"),
        new(due => $"🎯 Квест дня: {due}", "Нагорода — знання, які нікуди не дінуться 🏆", "Старт — кнопкою нижче 👇"),
    ];

    private static readonly Daily[] NbDaily =
    [
        new(due => $"🚪 Bank bank! Studytracker har med seg {due} til deg", "Alt ligger klart i «I dag», du trenger bare å åpne det.", "Noen minutter, så er dagen i boks ✅"),
        new(due => $"🎭 Dagens drama: {due} er fortsatt ikke repetert", "Hukommelsen er sjalu: stikker du ikke innom i dag, sniker noe seg unna 🫣",
            "Redd situasjonen på fem minutter 💪"),
        new(due => $"💪 Dagens oppvarming: {due}", "Kort, konkret og uten stress — sånn trenes hukommelsen.", "Du får dette til. Kjør på! 🚀"),
        new(due => $"☕ Te, pledd og {due}", "Perfekt tid for en kort repetisjon, selv om dagen er hektisk.", "I morgen sier hukommelsen takk 🧠"),
        new(due => $"📬 Du har fått en pakke: {due}", "Gratis frakt, og utpakkingen tar bare noen minutter.", "Åpne den mens den er fersk 🎁"),
        new(due => $"🎯 Dagens oppdrag: {due}", "Belønningen er kunnskap som blir værende 🏆", "Start med knappen under 👇"),
    ];

    private static readonly Daily[] EnDaily =
    [
        new(due => $"🚪 Knock knock! Studytracker brought you {due}", "It's all waiting in Today, you just need to open it.", "A few minutes and today counts ✅"),
        new(due => $"🎭 Today's drama: {due}, still not reviewed", "Memory is the jealous type: skip today and something quietly slips away 🫣",
            "Save the day in five minutes 💪"),
        new(due => $"💪 Today's warm-up: {due}", "Short, to the point and no rush. That's how memory gets stronger.", "You've got this. Let's go! 🚀"),
        new(due => $"☕ Tea, a blanket and {due}", "The perfect moment for a short review, even on a hectic day.", "Tomorrow your memory will thank you 🧠"),
        new(due => $"📬 A parcel for you: {due}", "Free delivery, and unpacking takes just a few minutes.", "Open it while it's fresh 🎁"),
        new(due => $"🎯 Today's quest: {due}", "The reward: knowledge that sticks around 🏆", "Start with the button below 👇"),
    ];

    private static Streak[] StreakVoices(string language) => language switch
    {
        "uk" => UkStreak,
        "nb" => NbStreak,
        _ => EnStreak,
    };

    private static readonly Streak[] UkStreak =
    [
        new(n => $"😱 Серія з {UkOfDays(n)} висить на волосинці!", "До півночі ще є час, але годинник цокає ⏳", "Одне коротке заняття — і драму скасовано."),
        new(n => $"😟 Трохи хвилюємося: твоя серія — {UkDays(n)}, а сьогодні ще тиша",
            "Так хочеться, щоб вона жила далі.", "Кілька хвилин — і можна спокійно засинати 🌙"),
        new(n => $"🔥 Уже {UkDays(n)} у серії! Не зупиняйся зараз", "Сьогоднішній день ще не зараховано.", "Коротка сесія — і серія росте далі 📈"),
        new(n => $"🕛 Опівночі серія з {UkOfDays(n)} перетвориться на гарбуз", "Але є чарівне закляття: одне коротке заняття ✨",
            "Встигнеш до півночі — і магія триває."),
        new(n => $"⏰ Серія: {UkDays(n)}. Сьогодні: поки нічого", "Ритм уже є — шкода віддавати його просто так.",
            "П'ять хвилин зараз, і завтра цифра стане більшою 💪"),
        new(n => $"🌙 Вечір, а серія з {UkOfDays(n)} ще чекає на тебе", "Нічого великого не треба — одна коротка сесія.",
            "Твоє завтрашнє «я» скаже «дякую» 💛"),
    ];

    private static readonly Streak[] NbStreak =
    [
        new(n => $"😱 Rekken din på {NbDays(n)} henger i en tynn tråd!", "Det er fortsatt tid før midnatt, men klokka tikker ⏳",
            "Én kort økt, så er dramaet avlyst."),
        new(n => $"😟 Vi er litt bekymret for rekken din på {NbDays(n)}", "Du har ikke studert i dag ennå, og det hadde vært synd å miste den.",
            "Noen minutter, så kan du sove godt 🌙"),
        new(n => $"🔥 Rekken er på {NbDays(n)}! Ikke stopp nå", "Dagen i dag er ikke telt med ennå.", "Én kort økt, så vokser rekken videre 📈"),
        new(n => $"🕛 Ved midnatt blir rekken på {NbDays(n)} til et gresskar", "Men det finnes en trylleformel: én kort økt ✨",
            "Rekker du det før midnatt, fortsetter magien."),
        new(n => $"⏰ Rekke: {NbDays(n)}. I dag: ingenting ennå", "Du har en god rytme, det er synd å gi den bort sånn uten videre.",
            "Fem minutter nå, så blir tallet større i morgen 💪"),
        new(n => $"🌙 Det er kveld, og rekken på {NbDays(n)} venter fortsatt på deg", "Det trengs ikke mye — bare én kort økt.",
            "Du kommer til å takke deg selv i morgen 💛"),
    ];

    private static readonly Streak[] EnStreak =
    [
        new(n => $"😱 Your {n}-day streak is hanging by a thread!", "There's still time before midnight, but the clock is ticking ⏳",
            "One short session and the drama is cancelled."),
        new(n => $"😟 We're a little worried about your {n}-day streak", "No study yet today, and it would be a shame to lose it.",
            "A few minutes and you can sleep easy 🌙"),
        new(n => $"🔥 {EnDays(n)} and counting! Don't stop now", "Today doesn't count yet.", "One short session and the streak keeps growing 📈"),
        new(n => $"🕛 At midnight your {n}-day streak turns into a pumpkin", "But there's a spell for that: one short session ✨",
            "Make it before midnight and the magic goes on."),
        new(n => $"⏰ Streak: {EnDays(n)}. Today: nothing yet", "You've got a good rhythm going, it'd be a shame to give it away.",
            "Five minutes now and tomorrow's number gets bigger 💪"),
        new(n => $"🌙 Evening's here, and your {n}-day streak is still waiting for you", "Nothing big needed, just one short session.",
            "Tomorrow's you will say thanks 💛"),
    ];

    // Without a streak of the user's own: only groups wait. As many as StreakVoices, the kind is the same
    private static Frame[] GroupsWaitingVoices(string language) => language switch
    {
        "uk" => UkGroupsWaiting,
        "nb" => NbGroupsWaiting,
        _ => EnGroupsWaiting,
    };

    private static readonly Frame[] UkGroupsWaiting =
    [
        new("👥 Команда тримає для тебе місце", "Одне заняття — і спільна серія живе далі 🔥"),
        new("🤝 Без тебе сьогодні не складеться", "Твоє заняття — важливий шматочок пазла 🧩"),
        new("😬 Група поглядає на годинник", "Встигни до півночі — і всі видихнуть 😮‍💨"),
        new("📣 Із групи передають привіт", "Твої кілька хвилин сьогодні рахуються для всіх 🎯"),
        new("🏃 Естафета! Паличку передають тобі", "Коротке заняття — і ти в грі 💪"),
        new("💛 Твоя група згадує про тебе", "Одного заняття досить, щоб усі рухалися разом."),
    ];

    private static readonly Frame[] NbGroupsWaiting =
    [
        new("👥 Laget holder av en plass til deg", "Én økt, så lever den felles rekken videre 🔥"),
        new("🤝 Uten deg går det ikke i dag", "Økta di er en viktig brikke i puslespillet 🧩"),
        new("😬 Gruppen kikker på klokka", "Rekk det før midnatt, så kan alle puste ut 😮‍💨"),
        new("📣 Hilsen fra gruppen din", "Minuttene dine i dag teller for alle 🎯"),
        new("🏃 Stafett! Pinnen går videre til deg", "Én kort økt, så er du med 💪"),
        new("💛 Gruppen din tenker på deg", "Én økt er nok til at alle holder følge."),
    ];

    private static readonly Frame[] EnGroupsWaiting =
    [
        new("👥 The team is saving you a seat", "One session and the shared streak lives on 🔥"),
        new("🤝 It won't come together without you today", "Your session is an important piece of the puzzle 🧩"),
        new("😬 Your group is watching the clock", "Make it before midnight and everyone can breathe out 😮‍💨"),
        new("📣 Your group says hi", "Your few minutes today count for everyone 🎯"),
        new("🏃 Relay time! The baton's coming to you", "One short session and you're in 💪"),
        new("💛 Your group is thinking of you", "One session is enough to keep everyone moving together."),
    ];

    private static Frame[] WeekVoices(string language) => language switch
    {
        "uk" => UkWeek,
        "nb" => NbWeek,
        _ => EnWeek,
    };

    private static readonly Frame[] UkWeek =
    [
        new("🗒️ Studytracker підбив підсумки твого тижня", "Новий тиждень — чиста сторінка. Почнемо? ✍️"),
        new("🏁 Тиждень позаду! Ось як він пройшов", "Кожен день із навчанням — ще одна цеглинка у фундамент 🧱"),
        new("📈 Свіжа статистика, ще тепла", "Цифри не брешуть: ти рухаєшся вперед 🚀"),
        new("🎬 У попередніх серіях «Мого тижня»…", "Наступна серія вже сьогодні. Не пропусти! 🍿"),
        new("💛 Маленький звіт про твій тиждень", "Пишаємося тобою. До зустрічі на новому тижні 👋"),
    ];

    private static readonly Frame[] NbWeek =
    [
        new("🗒️ Studytracker har oppsummert uka di", "Ny uke, blanke ark. Skal vi begynne? ✍️"),
        new("🏁 Uka er over! Slik gikk den", "Hver dag med studier er enda en murstein i grunnmuren 🧱"),
        new("📈 Fersk statistikk, fortsatt varm", "Tallene lyver ikke: du er på vei fremover 🚀"),
        new("🎬 Tidligere i serien «Uka mi» …", "Neste episode starter i dag. Ikke gå glipp av den! 🍿"),
        new("💛 En liten rapport om uka di", "Vi er stolte av deg. Vi ses i den nye uka 👋"),
    ];

    private static readonly Frame[] EnWeek =
    [
        new("🗒️ Studytracker has wrapped up your week", "New week, clean page. Shall we begin? ✍️"),
        new("🏁 That's a wrap on the week! Here's how it went", "Every day of study is another brick in the foundation 🧱"),
        new("📈 Fresh stats, still warm", "The numbers don't lie: you're moving forward 🚀"),
        new("🎬 Previously on \"My Week\"…", "The next episode starts today. Don't miss it! 🍿"),
        new("💛 A little report on your week", "We're proud of you. See you in the new week 👋"),
    ];

    private static Frame[] DigestVoices(string language) => language switch
    {
        "uk" => UkDigest,
        "nb" => NbDigest,
        _ => EnDigest,
    };

    private static readonly Frame[] UkDigest =
    [
        new("☀️ Доброго ранку! Ось що вчора було в групах"),
        new("📰 Груповий вісник: учорашні новини", "Далі буде 🗞️"),
        new("🗣️ Що нового в групах? Розповідаємо", "Сьогодні новини твориш ти 😉"),
        new("🎬 Учора в групах: короткий огляд"),
        new("🌅 Новий день, свіжі новини з груп", "Гарного дня й легкого навчання!"),
        new("📬 Звіт із твоїх груп за вчора", "Подивимося, що принесе сьогодні 💪"),
    ];

    private static readonly Frame[] NbDigest =
    [
        new("☀️ God morgen! Dette skjedde i gruppene i går"),
        new("📰 Gruppeavisa: gårsdagens nyheter", "Fortsettelse følger 🗞️"),
        new("🗣️ Hva er nytt i gruppene? Her er det", "I dag er det du som lager nyhetene 😉"),
        new("🎬 I går i gruppene: et kort sammendrag"),
        new("🌅 Ny dag, ferske nyheter fra gruppene", "Ha en fin dag, og lykke til med studiene!"),
        new("📬 Rapport fra gruppene dine for i går", "La oss se hva dagen i dag bringer 💪"),
    ];

    private static readonly Frame[] EnDigest =
    [
        new("☀️ Good morning! Here's what happened in your groups yesterday"),
        new("📰 The group gazette: yesterday's news", "To be continued 🗞️"),
        new("🗣️ What's new in your groups? Here's the scoop", "Today you're the one making the news 😉"),
        new("🎬 Yesterday in your groups, in short"),
        new("🌅 New day, fresh news from your groups", "Have a good day and happy studying!"),
        new("📬 Your groups' report for yesterday", "Let's see what today brings 💪"),
    ];

    private static Frame[] RankingVoices(string language) => language switch
    {
        "uk" => UkRanking,
        "nb" => NbRanking,
        _ => EnRanking,
    };

    private static readonly Frame[] UkRanking =
    [
        new("🏆 Тиждень завершено — оголошуємо результати!", "Таблицю обнулено, усі знову на старті 🏁"),
        new("🥁 Барабанний дріб… місця за минулий тиждень", "Новий тиждень — новий шанс піднятися вище 📈"),
        new("🎙️ Спортивні новини: підсумки тижня в групах", "Новий матч уже почався, рахунок 0:0 ⚽"),
        new("📋 Турнірна таблиця минулого тижня", "З понеділка всі знову рівні. Час діяти 💪"),
        new("✨ Хто ж минулого тижня сяяв найяскравіше?", "Новий тиждень, чиста сторінка. Твій хід 😉"),
    ];

    private static readonly Frame[] NbRanking =
    [
        new("🏆 Uka er over — her er resultatene!", "Tabellen er nullstilt, alle står på startstreken igjen 🏁"),
        new("🥁 Trommevirvel … forrige ukes plasseringer", "Ny uke, ny sjanse til å klatre 📈"),
        new("🎙️ Sportsnytt: ukens resultater i gruppene", "Ny kamp er i gang, og stillingen er 0–0 ⚽"),
        new("📋 Tabellen for forrige uke", "Fra mandag er alle like igjen. På tide å sette i gang 💪"),
        new("✨ Hvem skinte sterkest forrige uke?", "Ny uke, blanke ark. Ditt trekk 😉"),
    ];

    private static readonly Frame[] EnRanking =
    [
        new("🏆 The week is over — here are the results!", "The table's been reset, everyone's back on the start line 🏁"),
        new("🥁 Drum roll… last week's places", "New week, new chance to climb 📈"),
        new("🎙️ Sports desk: last week's results in your groups", "A new match has kicked off, it's 0–0 ⚽"),
        new("📋 Last week's league table", "From Monday everyone's level again. Time to get going 💪"),
        new("✨ Who shone brightest last week?", "New week, clean slate. Your move 😉"),
    ];

    private static Nudging[] NudgeVoicesOf(string language) => language switch
    {
        "uk" => UkNudge,
        "nb" => NbNudge,
        _ => EnNudge,
    };

    private static readonly Nudging[] UkNudge =
    [
        new(from => $"📣 {from} кличе тебе!", (_, group, phrase) => $"Із групи «{group}» прилетіло: «{phrase}»"),
        new(from => $"👋 Тебе шукає {from}", (_, group, phrase) => $"Повідомлення з групи «{group}»: «{phrase}»"),
        new(from => $"🔔 Дзень! Легенький штурхан від {from}", (from, group, phrase) => $"{from} з групи «{group}» каже: «{phrase}»"),
        new(from => $"🫵 {from} вірить у тебе", (_, group, phrase) => $"І передає з групи «{group}»: «{phrase}»"),
        new(from => $"💌 Записка від {from}", (_, group, phrase) => $"Із групи «{group}», дослівно: «{phrase}»"),
        new(from => $"⚡ {from} підштовхує тебе до заняття", (_, group, phrase) => $"Група «{group}» на зв'язку: «{phrase}»"),
    ];

    private static readonly Nudging[] NbNudge =
    [
        new(from => $"📣 {from} roper på deg!", (_, group, phrase) => $"Fra gruppen «{group}»: «{phrase}»"),
        new(from => $"👋 {from} ser etter deg", (_, group, phrase) => $"Melding fra gruppen «{group}»: «{phrase}»"),
        new(from => $"🔔 Pling! En liten dytt fra {from}", (from, group, phrase) => $"{from} i gruppen «{group}» sier: «{phrase}»"),
        new(from => $"🫵 {from} har troen på deg", (_, group, phrase) => $"Og sender en hilsen fra gruppen «{group}»: «{phrase}»"),
        new(from => $"💌 En lapp fra {from}", (_, group, phrase) => $"Rett fra gruppen «{group}», ordrett: «{phrase}»"),
        new(from => $"⚡ {from} gir deg et puff mot dagens økt", (_, group, phrase) => $"Gruppen «{group}» melder: «{phrase}»"),
    ];

    private static readonly Nudging[] EnNudge =
    [
        new(from => $"📣 {from} is calling you!", (_, group, phrase) => $"Word from \"{group}\": \"{phrase}\""),
        new(from => $"👋 {from} is looking for you", (_, group, phrase) => $"A message from \"{group}\": \"{phrase}\""),
        new(from => $"🔔 Ding! A little nudge from {from}", (from, group, phrase) => $"{from} from \"{group}\" says: \"{phrase}\""),
        new(from => $"🫵 {from} believes in you", (_, group, phrase) => $"And sends this from \"{group}\": \"{phrase}\""),
        new(from => $"💌 A note from {from}", (_, group, phrase) => $"Straight from \"{group}\", word for word: \"{phrase}\""),
        new(from => $"⚡ {from} is nudging you towards today's session", (_, group, phrase) => $"\"{group}\" checking in: \"{phrase}\""),
    ];
}
