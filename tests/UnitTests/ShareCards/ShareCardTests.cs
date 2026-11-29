using System.Text.Json;
using Application.DTOs.MaterialHistory;
using Application.DTOs.Profile;
using Application.Interfaces;
using Application.ShareCards;
using Application.ShareCards.Templates;
using Application.Services;
using Domain.Entities;
using Domain.Utility.Milestone;
using Domain.Utility.Share;
using Moq;
using Shouldly;
using UnitTests.Services;

namespace UnitTests.ShareCards;

public class ShareCardTemplateTests
{
    private static readonly DateTime Now = new(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);

    private static MaterialHistoryDto History(EssaySnapshotDto? first = null, EssaySnapshotDto? latest = null) => new()
    {
        MaterialId = Guid.NewGuid(),
        Today = new DateOnly(2026, 11, 29),
        From = new DateOnly(2025, 12, 1),
        To = new DateOnly(2026, 11, 29),
        IsPartial = false,
        Summary = new MaterialHistorySummaryDto
        {
            ActiveSeconds = 7 * 3600 + 120, Sessions = 37, ActiveDays = 21, QuestionsAnswered = 140, QuestionsCorrect = 100,
            CardsReviewed = 310, CardsRemembered = 250, WordsAdded = 260, WordsLearned = 123, EssaysChecked = 2,
            MasteryPercent = 64.4, CurrentStreakDays = 3, LongestStreakDays = 12,
            FirstStudiedOn = new DateOnly(2026, 9, 1), LastStudiedOn = new DateOnly(2026, 11, 29),
        },
        Days = [],
        Timeline = [],
        HardestWords = [],
        Essays = new EssayEvolutionDto { First = first, Latest = latest },
        Wreath = new WreathDto { Leaves = 9, MaxLeaves = 24, IsClosed = false, HasGoldLeaf = false },
    };

    private static MaterialHistoryDayDto FirstDay(double mastery) => new()
    {
        Date = new DateOnly(2026, 9, 1), Events = 4, ActiveSeconds = 300, Sessions = 1, QuestionsAnswered = 4,
        QuestionsCorrect = 2, CardsReviewed = 0, CardsRemembered = 0, WordsAdded = 0, WordsLearned = 0, EssaysChecked = 0,
        MasteryPercent = mastery,
    };

    private static EssaySnapshotDto Essay(int score) => new()
    {
        NoteId = Guid.NewGuid(), Title = "Essay", WrittenAt = Now, CheckedAt = Now, WordCount = 200, UniqueWords = 120,
        Score = score, Errors = 3,
    };

    private static CardInput Input(HistoryVisibility visibility, MaterialHistoryDto? history = null, MaterialMilestone? milestone = null) =>
        new([new CardSource(Guid.NewGuid(), "Norsk B1", history ?? History(), FirstDay(5))], visibility, milestone, null, "ABCDEFGH", Now);

    private static HistoryVisibility Show(bool hide = false, params HistoryMetric[] metrics) => new(metrics.ToHashSet(), hide);

    [Fact]
    public void NothingTurnedOn_ShowsNothing_NotEvenTheTitle()
    {
        var material = new ThenVsNowTemplate().Build(Input(Show())).Materials.ShouldHaveSingleItem();

        material.Title.ShouldBeNull();
        material.Wreath.ShouldBeNull();
        material.Metrics.ShouldBeEmpty();
    }

    [Fact]
    public void OnlyWhatIsTurnedOn_IsInTheSnapshot()
    {
        var snapshot = new ThenVsNowTemplate().Build(Input(Show(false, HistoryMetric.MaterialTitle, HistoryMetric.Mastery, HistoryMetric.TimeSpent)));
        var material = snapshot.Materials.Single();

        material.Title.ShouldBe("Norsk B1");
        material.Wreath.ShouldBeNull();
        material.Metrics.Select(x => x.Key).ShouldBe([HistoryMetric.TimeSpent, HistoryMetric.Mastery]);
        var mastery = material.Metrics.Single(x => x.Key == HistoryMetric.Mastery);
        mastery.Now.ShouldBe(new MetricValue(64.4, null));
        mastery.Then.ShouldBe(new MetricValue(5, null));
        material.Since.ShouldBe(new DateOnly(2026, 9, 1));
    }

    [Fact]
    public void HiddenNumbers_ShowOnlyTheStepReached()
    {
        var visibility = Show(true, HistoryMetric.TimeSpent, HistoryMetric.WordsLearned, HistoryMetric.Mastery);

        var metrics = new ThenVsNowTemplate().Build(Input(visibility)).Materials.Single().Metrics.ToDictionary(x => x.Key);

        // 7 h 2 min → "5 h+", 123 words → "100+", 64.4% → "60%+"
        metrics[HistoryMetric.TimeSpent].Now.ShouldBe(new MetricValue(null, 5 * 3600));
        metrics[HistoryMetric.WordsLearned].Now.ShouldBe(new MetricValue(null, 100));
        metrics[HistoryMetric.Mastery].Now.ShouldBe(new MetricValue(null, 60));
    }

    [Fact]
    public void EssayScore_ThenIsTheFirstEssay_NowTheLatest_AndAbsentWithoutEssays()
    {
        var withEssays = new ThenVsNowTemplate().Build(Input(Show(false, HistoryMetric.EssayScore), History(Essay(52), Essay(78))));
        var essay = withEssays.Materials.Single().Metrics.Single();
        (essay.Then, essay.Now).ShouldBe((new MetricValue(52, null), new MetricValue(78, null)));

        new ThenVsNowTemplate().Build(Input(Show(false, HistoryMetric.EssayScore))).Materials.Single().Metrics.ShouldBeEmpty();
    }

    [Fact]
    public void MilestoneCard_CarriesItsMilestone_AndNoThen()
    {
        var milestone = new MaterialMilestone
        {
            Id = Guid.NewGuid(), Type = MilestoneType.Streak, Threshold = 7, AchievedAt = Now, CreatedAt = Now,
        };

        var snapshot = new MilestoneTemplate().Build(Input(Show(false, HistoryMetric.Mastery, HistoryMetric.Wreath), milestone: milestone));

        snapshot.Milestone.ShouldBe(new CardMilestone(MilestoneType.Streak, 7, Now));
        var material = snapshot.Materials.Single();
        material.Since.ShouldBeNull();
        material.Wreath!.Leaves.ShouldBe(9);
        material.Metrics.Single().Then.ShouldBeNull();
    }

    [Fact]
    public void Snapshot_SerializesWithoutWhatWasLeftOut()
    {
        var json = JsonSerializer.Serialize(new ThenVsNowTemplate().Build(Input(Show())), ShareCardSnapshot.Json);

        json.ShouldContain("\"template\":\"ThenVsNow\"");
        json.ShouldNotContain("title");
        json.ShouldNotContain("displayName");
        json.ShouldNotContain("Norsk");
    }
}

public class ReferralTests
{
    private static readonly DateTime Now = new(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);

    private readonly Guid _userId = Guid.NewGuid();
    private readonly UserProfileServiceTests.FakeProfiles _profiles = new();
    private readonly Mock<INotificationRepository> _settings = new();
    private readonly UserProfileService _sut;

    public ReferralTests()
    {
        var user = new Mock<IUserContext>();
        user.Setup(x => x.UserId).Returns(_userId);
        var time = new Mock<TimeProvider>();
        time.Setup(x => x.GetUtcNow()).Returns(new DateTimeOffset(Now));
        _sut = new UserProfileService(_profiles, _settings.Object, user.Object, time.Object);
    }

    private Guid Referrer(string code)
    {
        var id = Guid.NewGuid();
        _profiles.Rows.Add(new UserProfile { UserId = id, InterfaceLanguage = "uk", ReferralCode = code, CreatedAt = Now });
        return id;
    }

    [Fact]
    public async Task NewAccount_WithACode_IsCounted()
    {
        var referrer = Referrer("ABCDEFGH");

        await _sut.UpdateAsync(new ProfileUpdateDto { TimeZone = "Europe/Oslo", ReferralCode = " abcdefgh " });

        var profile = _profiles.Rows.Single(x => x.UserId == _userId);
        profile.ReferredByUserId.ShouldBe(referrer);
        profile.ReferredAt.ShouldBe(Now);
    }

    [Fact]
    public async Task ExistingAccount_IsNeverCounted()
    {
        Referrer("ABCDEFGH");
        _profiles.Rows.Add(new UserProfile { UserId = _userId, InterfaceLanguage = "uk", CreatedAt = Now.AddDays(-30) });

        await _sut.UpdateAsync(new ProfileUpdateDto { TimeZone = "Europe/Oslo", ReferralCode = "ABCDEFGH" });

        _profiles.Rows.Single(x => x.UserId == _userId).ReferredByUserId.ShouldBeNull();
    }

    [Fact]
    public async Task AccountFromBeforeProfiles_IsNotNew()
    {
        Referrer("ABCDEFGH");
        _settings.Setup(x => x.GetSettingsAsync(_userId)).ReturnsAsync(new UserNotificationSettings
        {
            UserId = _userId, TimeZone = "Europe/Oslo", Language = "uk", CreatedAt = Now.AddMonths(-3),
        });

        await _sut.UpdateAsync(new ProfileUpdateDto { ReferralCode = "ABCDEFGH" });

        _profiles.Rows.Single(x => x.UserId == _userId).ReferredByUserId.ShouldBeNull();
    }

    [Theory]
    [InlineData("NOPE")]
    [InlineData("ZZZZZZZZ")]
    [InlineData(null)]
    public async Task UnknownOrBrokenCode_IsIgnored_AndTheProfileStillSaves(string? code)
    {
        Referrer("ABCDEFGH");

        await _sut.UpdateAsync(new ProfileUpdateDto { TimeZone = "Europe/Oslo", ReferralCode = code });

        var profile = _profiles.Rows.Single(x => x.UserId == _userId);
        profile.TimeZone.ShouldBe("Europe/Oslo");
        profile.ReferredByUserId.ShouldBeNull();
    }

    [Fact]
    public async Task ReferralCode_IsMadeOnce_AndKept()
    {
        var first = await _sut.GetReferralCodeAsync(_userId);
        var second = await _sut.GetReferralCodeAsync(_userId);

        first.ShouldBe(second);
        ReferralCodes.Normalize(first).ShouldBe(first);
    }

    [Theory]
    [InlineData("abcdefgh", "ABCDEFGH")]
    [InlineData("ABCDEFG0", null)] // zero is never in a code
    [InlineData("ABC", null)]
    public void Normalize_AcceptsOnlyRealCodes(string input, string? expected)
    {
        ReferralCodes.Normalize(input).ShouldBe(expected);
    }
}
