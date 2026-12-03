using System.Text.Json;
using Application.DTOs.Notification;
using Application.Notifications;
using Application.Telegram;
using Domain.Utility.Notification;
using Shouldly;

namespace UnitTests.Groups;

public class GroupNotificationTextsTests
{
    private static readonly Guid Articles = Guid.NewGuid();
    private static readonly Guid Verbs = Guid.NewGuid();
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    [Fact]
    public void WaitingGroupsOnly_SpeakOfTheGroup_NotOfAZeroStreak()
    {
        var text = NotificationTexts.StreakAtRisk("uk", new StreakAtRiskData(0, [new GroupWaitingData(Articles, "Артиклі", 2, 3, 5)]));

        text.Subject.ShouldBe("👥 Група чекає на тебе сьогодні");
        text.Lines[0].ShouldBe("«Артиклі»: сьогодні вже вчилися 2 з 3, спільна серія 5 днів");
        text.Path.ShouldBe($"/groups/{Articles}");
    }

    [Fact]
    public void OwnStreak_KeepsItsWords_AndAddsTheGroups()
    {
        var text = NotificationTexts.StreakAtRisk("en-GB", new StreakAtRiskData(4, [new GroupWaitingData(Articles, "Articles", 1, 2, 0)]));

        text.Subject.ShouldContain("4-day streak");
        text.Lines.Last().ShouldBe("\"Articles\": 1 of 2 studied today");
    }

    [Fact]
    public void Digest_SaysWhatHappened_InOneMessageForAllGroups()
    {
        var text = NotificationTexts.GroupDigest("uk", new GroupDigestData(
        [
            new GroupDigestItem(Articles, "Артиклі", ["Taras"], 12, true, 2, 1),
            new GroupDigestItem(Verbs, "Дієслова", [], 0, false, null, null),
        ]));

        text.Lines.ShouldBe(
        [
            "«Артиклі»: долучилися Taras; спільна серія 12 днів ✅; тепер ти на 2 місці (↑1)",
            "«Дієслова»: учора вчилися не всі, спільна серія почнеться знову",
        ]);
        // Several groups: the button opens "Today", where all of them are
        text.Path.ShouldBe("/app");
    }

    [Fact]
    public void WeeklyRanking_NamesTheLeader_OrCongratulates()
    {
        var text = NotificationTexts.WeeklyRanking("uk", new WeeklyRankingData("2026-11-30", "2026-12-06",
        [
            new WeeklyRankingItem(Articles, "Артиклі", 1, 4, 74, null),
            new WeeklyRankingItem(Verbs, "Дієслова", 3, 5, 21, "Ingrid"),
        ]));

        text.Lines[0].ShouldBe("«Артиклі»: 1 місце з 4, 74 бали, перше місце твоє 🎉");
        text.Lines[1].ShouldBe("«Дієслова»: 3 місце з 5, 21 бал, перше місце — Ingrid");
    }

    [Fact]
    public void BeforeSending_GroupsLeftSince_AreTakenOut()
    {
        var digest = JsonSerializer.SerializeToDocument(new GroupDigestData(
        [
            new GroupDigestItem(Articles, "Артиклі", ["Taras"], null, null, null, null),
            new GroupDigestItem(Verbs, "Дієслова", ["Ola"], null, null, null, null),
        ]), Web);

        var message = TelegramTexts.FromNotification("uk", "https://st.test", NotificationType.GroupDigest, digest, new HashSet<Guid> { Verbs });

        message!.Text.ShouldContain("Дієслова");
        message.Text.ShouldNotContain("Артиклі");
        TelegramTexts.FromNotification("uk", "https://st.test", NotificationType.GroupDigest, digest, new HashSet<Guid>()).ShouldBeNull();
    }

    [Fact]
    public void AGroupReminder_ForGroupsAllLeft_IsNotSent_ButAnOwnStreakStillIs()
    {
        var onlyGroups = JsonSerializer.SerializeToDocument(new StreakAtRiskData(0, [new GroupWaitingData(Articles, "A", 1, 2, 3)]), Web);
        var withOwn = JsonSerializer.SerializeToDocument(new StreakAtRiskData(6, [new GroupWaitingData(Articles, "A", 1, 2, 3)]), Web);
        var none = new HashSet<Guid>();

        TelegramTexts.FromNotification("uk", "https://st.test", NotificationType.StreakAtRisk, onlyGroups, none).ShouldBeNull();
        var own = TelegramTexts.FromNotification("uk", "https://st.test", NotificationType.StreakAtRisk, withOwn, none);
        own!.Text.ShouldContain("6");
        own.Text.ShouldNotContain("«A»");
    }

    [Fact]
    public void StreakCommand_ListsTheGroups()
    {
        var message = TelegramTexts.Streak("uk", "https://st.test",
            new Application.DTOs.Statistics.StudyStreakDto { CurrentStreakDays = 2, LongestStreakDays = 5, StudiedToday = true },
            [new Application.Interfaces.GroupStreakLine("Артиклі", true, 7, 1, 3, false), new Application.Interfaces.GroupStreakLine("Дієслова", false, 2, 0, 0, true)]);

        message.Text.ShouldContain("«Артиклі»: спільна серія 7 днів, сьогодні вчилися 1 з 3");
        message.Text.ShouldContain("«Дієслова»: твоя серія тут 2 дні ✅");
    }

    [Theory]
    [InlineData("uk")]
    [InlineData("nb")]
    [InlineData("en-GB")]
    public void NudgePhrases_AreFixedAndDifferent_InEachLanguage(string language)
    {
        Enum.GetValues<Domain.Utility.Group.NudgePhrase>().Select(x => NotificationTexts.NudgeText(language, x)).Distinct().Count().ShouldBe(3);
    }

    [Fact]
    public void ANudgeInTelegram_OpensTheGroup_AndOffersToStopNudges()
    {
        var data = JsonSerializer.SerializeToDocument(new NudgeData(Articles, "Артиклі", "Olena", Domain.Utility.Group.NudgePhrase.GroupWaits), Web);

        var message = TelegramTexts.FromNotification("uk", "https://st.test", NotificationType.Nudge, data, new HashSet<Guid> { Articles })!;

        message.Text.ShouldContain("Olena з групи «Артиклі»: Група чекає на тебе 🔥");
        message.Buttons[0].Url.ShouldBe($"https://st.test/groups/{Articles}");
        message.Buttons[1].CallbackData.ShouldBe(TelegramTexts.NudgesOffData);
        // From a group the user has left since: not sent
        TelegramTexts.FromNotification("uk", "https://st.test", NotificationType.Nudge, data, new HashSet<Guid>()).ShouldBeNull();
    }
}
