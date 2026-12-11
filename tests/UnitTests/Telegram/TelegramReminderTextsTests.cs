using Application.DTOs.Notification;
using Application.Notifications;
using Application.Telegram;
using Domain.Utility.Group;
using Domain.Utility.Notification;
using Shouldly;

namespace UnitTests.Telegram;

public class TelegramReminderTextsTests
{
    private static readonly Guid Articles = Guid.NewGuid();
    private static readonly Guid Verbs = Guid.NewGuid();

    private static readonly DailyReviewData Daily = new(23, 4, [], 7);
    private static readonly GroupWaitingData ArticlesWaiting = new(Articles, "Артиклі", 2, 3, 5);
    private static readonly GroupWaitingData VerbsWaiting = new(Verbs, "Verbs", 1, 4, 0);
    private static readonly WeeklyDigestData Week = new("2026-11-30", "2026-12-06", 5, 9, 3, 20, 80, 70, 76.5, 40,
        [new WeakTopicData("Biology", 50, 4)]);
    private static readonly GroupDigestData Digest = new(
    [
        new GroupDigestItem(Articles, "Артиклі", ["Taras"], 12, true, 2, 1),
        new GroupDigestItem(Verbs, "Verbs", [], 0, false, null, null),
    ]);
    private static readonly WeeklyRankingData Ranking = new("2026-11-30", "2026-12-06",
    [
        new WeeklyRankingItem(Articles, "Артиклі", 1, 4, 74, null),
        new WeeklyRankingItem(Verbs, "Verbs", 3, 5, 21, "Ingrid"),
    ]);
    private static readonly NudgeData Nudge = new(Articles, "Артиклі", "Olena", NudgePhrase.GroupWaits);

    public static TheoryData<string> Languages => new(NotificationOptions.Languages);

    [Theory]
    [MemberData(nameof(Languages))]
    public void EveryVoice_OfEveryKind_KeepsAllTheFacts(string language)
    {
        var fresh = Pick(language, "4 нові слова", "4 nye ord", "4 new words");
        var due = NotificationTexts.Due(language, 23, 7);
        var kinds = new (string Kind, int Count, Func<int, TelegramReminderTexts.Reminder> Say, string[] Facts)[]
        {
            ("daily", TelegramReminderTexts.DailyReviewVoices,
                v => TelegramReminderTexts.DailyReview(language, Daily, v), [due, fresh]),
            ("daily after days away", TelegramReminderTexts.DailyReviewVoices,
                v => TelegramReminderTexts.DailyReview(language, Daily with { DaysAway = 3 }, v),
                [due, fresh, NotificationTexts.Away(language, 3)!]),
            ("own streak", TelegramReminderTexts.StreakAtRiskVoices,
                v => TelegramReminderTexts.StreakAtRisk(language, new StreakAtRiskData(17, [ArticlesWaiting]), v),
                ["17", NotificationTexts.WaitingLine(language, ArticlesWaiting)]),
            ("groups waiting", TelegramReminderTexts.StreakAtRiskVoices,
                v => TelegramReminderTexts.StreakAtRisk(language, new StreakAtRiskData(0, [ArticlesWaiting, VerbsWaiting]), v),
                [NotificationTexts.WaitingLine(language, ArticlesWaiting), NotificationTexts.WaitingLine(language, VerbsWaiting)]),
            ("weekly digest", TelegramReminderTexts.WeeklyDigestVoices,
                v => TelegramReminderTexts.WeeklyDigest(language, Week, v), [..NotificationTexts.WeekLines(language, Week)]),
            ("group digest", TelegramReminderTexts.GroupDigestVoices,
                v => TelegramReminderTexts.GroupDigest(language, Digest, v), [..NotificationTexts.DigestLines(language, Digest)]),
            ("weekly ranking", TelegramReminderTexts.WeeklyRankingVoices,
                v => TelegramReminderTexts.WeeklyRanking(language, Ranking, v), [..NotificationTexts.RankingLines(language, Ranking)]),
            ("nudge", TelegramReminderTexts.NudgeVoices,
                v => TelegramReminderTexts.Nudge(language, Nudge, v),
                ["Olena", "Артиклі", NotificationTexts.NudgeText(language, NudgePhrase.GroupWaits)]),
        };

        foreach (var (kind, count, say, facts) in kinds)
        {
            count.ShouldBeInRange(6, 7, kind);
            var voices = Enumerable.Range(0, count).Select(say).ToList();

            foreach (var (said, voice) in voices.Select((x, i) => (x, i)))
            {
                var where = $"{language}, {kind}, voice {voice}";
                said.Headline.ShouldNotBeNullOrWhiteSpace(where);
                said.Lines.ShouldNotBeEmpty(where);
                said.Lines.ShouldAllBe(x => !string.IsNullOrWhiteSpace(x), where);
                said.Button.ShouldNotBeNullOrWhiteSpace(where);
                said.Path.ShouldStartWith("/", Case.Sensitive, where);
                said.Text.Length.ShouldBeLessThan(4096, where);
                // A template that lost its $ would show the placeholder itself
                said.Text.ShouldNotContain("{", Case.Sensitive, where);
                foreach (var fact in facts) said.Text.ShouldContain(fact, Case.Sensitive, where);
            }

            // A language with fewer voices than English would wrap around and repeat one
            voices.Select(x => x.Text).Distinct().Count().ShouldBe(count, $"{language}, {kind}");
        }
    }

    [Fact]
    public void UkrainianStreak_AgreesWithTheNumber_InEveryVoice()
    {
        foreach (var voice in Enumerable.Range(0, TelegramReminderTexts.StreakAtRiskVoices))
        {
            var text = TelegramReminderTexts.StreakAtRisk("uk", new StreakAtRiskData(21), voice).Text;

            // 21 день, з 21 дня; never "21 дні" or "21 днів"
            text.ShouldContain("21");
            text.ShouldNotContain("21 дні");
        }
    }

    [Fact]
    public void WithoutATurn_ATelegramReminder_IsTheEmailsWords()
    {
        var email = NotificationTexts.WeeklyDigest("uk", Week);

        var said = TelegramReminderTexts.WeeklyDigest("uk", Week, 0);

        said.Text.ShouldBe($"{email.Subject}\n\n{string.Join("\n", email.Lines)}");
    }

    [Fact]
    public void TheSameVoice_NeverComesTwiceRunning_AndEveryVoiceComesOncePerRound()
    {
        foreach (var count in Enumerable.Range(2, 6))
        {
            foreach (var user in Enumerable.Range(0, 100).Select(_ => Guid.NewGuid()))
            {
                var start = count * 105_000L;
                var voices = Enumerable.Range(0, count * 12)
                    .Select(turn => TelegramVoice.Pick(new ReminderTurn(user, start + turn), NotificationType.DailyReview, count))
                    .ToList();

                voices.ShouldAllBe(x => x >= 0 && x < count);
                voices.Zip(voices.Skip(1)).ShouldAllBe(x => x.First != x.Second);
                voices.Chunk(count).ShouldAllBe(round => round.Distinct().Count() == count);
            }
        }
    }

    [Fact]
    public void Voices_AreShuffledPerUser_AndTheSameOnEveryCall()
    {
        var turn = 740_000L;
        var users = Enumerable.Range(0, 200).Select(_ => Guid.NewGuid()).ToList();

        var voices = users.Select(x => TelegramVoice.Pick(new ReminderTurn(x, turn), NotificationType.StreakAtRisk, 7)).ToList();

        voices.Distinct().Count().ShouldBeGreaterThanOrEqualTo(5);
        users.Select(x => TelegramVoice.Pick(new ReminderTurn(x, turn), NotificationType.StreakAtRisk, 7)).ShouldBe(voices);
    }

    [Fact]
    public void Turns_CountDaysAndWeeks_FromThePeriodKey()
    {
        var user = Guid.NewGuid();
        var at = new DateTime(2026, 12, 11, 9, 0, 0, DateTimeKind.Utc);
        long Turn(string? key, DateTime? time = null) => TelegramVoice.TurnOf(user, key, time ?? at).Number;

        (Turn("2026-12-12") - Turn("2026-12-11")).ShouldBe(1);
        (Turn("2027-01-01") - Turn("2026-12-31")).ShouldBe(1);
        (Turn("2026-W50") - Turn("2026-W49")).ShouldBe(1);
        // 2026 has 53 ISO weeks
        (Turn("2027-W01") - Turn("2026-W53")).ShouldBe(1);
        // Nudges come several a day: the second they were made in tells them apart
        (Turn("2026-12-11:0a1b2", at.AddSeconds(1)) - Turn("2026-12-11:0a1b2")).ShouldBe(1);
        Turn("2026-W99").ShouldBe(Turn(null));
    }

    private static string Pick(string language, string uk, string nb, string en) => language switch
    {
        "uk" => uk,
        "nb" => nb,
        _ => en,
    };
}
