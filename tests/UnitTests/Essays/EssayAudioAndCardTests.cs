using Application.Essays;
using Application.ShareCards;
using Application.ShareCards.Templates;
using Domain.Utility.Share;
using Shouldly;

namespace UnitTests.Essays;

public class EssayAudioTests
{
    [Fact]
    public void CorrectedText_ChangesOnlyTheMarkedFragments()
    {
        const string text = "Dort ich habe einen Freund getroffen, weil er wollte Kaffee trinken.";
        var corrections = new[]
        {
            new AppliedCorrection(0, 13, "Dort habe ich"),
            new AppliedCorrection(38, 67, "weil er Kaffee trinken wollte"),
        };

        EssayAudio.CorrectedText(text, corrections)
            .ShouldBe("Dort habe ich einen Freund getroffen, weil er Kaffee trinken wollte.");
    }

    [Fact]
    public void CorrectedText_SkipsOverlappingAndOutOfRangeCorrections()
    {
        const string text = "abc def ghi";
        var corrections = new[]
        {
            new AppliedCorrection(4, 7, "DEF"),
            new AppliedCorrection(5, 9, "xx"),
            new AppliedCorrection(20, 25, "nope"),
        };

        EssayAudio.CorrectedText(text, corrections).ShouldBe("abc DEF ghi");
    }

    [Fact]
    public void Batches_FitTheSpeechServiceAndCutBetweenSentences()
    {
        var sentence = string.Join(' ', Enumerable.Repeat("Ein ganz normaler Satz", 20)) + ".";
        var text = string.Join(' ', Enumerable.Repeat(sentence, 20));
        var longOne = string.Join(' ', Enumerable.Repeat("Wort", 1500));

        var batches = EssayAudio.Batches(text + "\n" + longOne, 3500);

        batches.ShouldAllBe(x => x.Length <= 3500);
        batches.Take(batches.Count - 3).ShouldAllBe(x => x.EndsWith("."));
        string.Join(" ", batches).Replace(" ", "").Length.ShouldBe((text + longOne).Replace(" ", "").Replace("\n", "").Length);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1999, 1)]
    [InlineData(2000, 1)]
    [InlineData(2001, 2)]
    [InlineData(4500, 3)]
    public void Units_ArePerStartedTwoThousandCharacters(int length, int units) =>
        EssayAudio.Units(new string('a', length)).ShouldBe(units);
}

public class EssayProgressCardTests
{
    private static CardInput Input(bool hide, params int[] scores) => new(
        [],
        new HistoryVisibility(new HashSet<HistoryMetric>(), hide),
        null,
        null,
        "CODE1234",
        new DateTime(2026, 11, 30, 0, 0, 0, DateTimeKind.Utc),
        Essay: new EssayCardInput("en-GB", "Ielts/B2/Essay", scores.Length,
            scores.Select((s, i) => new EssayCardReview(s, $"{5 + i}.5", new DateTime(2026, 11, 1 + i, 0, 0, 0, DateTimeKind.Utc))).ToList()));

    [Fact]
    public void Card_ComparesTheFirstAndLatestScore_WithoutAnyText()
    {
        var snapshot = new EssayProgressTemplate().Build(Input(false, 61, 70, 78));

        snapshot.Template.ShouldBe(ShareCardTemplate.EssayProgress);
        snapshot.Materials.ShouldBeEmpty();
        var essay = snapshot.Essay!;
        essay.FirstScore!.Value.ShouldBe(61);
        essay.LatestScore.Value.ShouldBe(78);
        essay.FirstResult.ShouldBe("5.5");
        essay.LatestResult.ShouldBe("7.5");
        essay.Drafts.ShouldBe(3);
        System.Text.Json.JsonSerializer.Serialize(snapshot, ShareCardSnapshot.Json).ShouldNotContain("text", Case.Insensitive);
    }

    [Fact]
    public void HiddenNumbers_ShowTens_AndNoExamResult()
    {
        var essay = new EssayProgressTemplate().Build(Input(true, 61, 78)).Essay!;

        essay.LatestScore.Value.ShouldBeNull();
        essay.LatestScore.AtLeast.ShouldBe(70);
        essay.FirstScore!.AtLeast.ShouldBe(60);
        essay.LatestResult.ShouldBeNull();
    }

    [Fact]
    public void OneReview_HasNothingToCompare()
    {
        var essay = new EssayProgressTemplate().Build(Input(false, 70)).Essay!;

        essay.FirstScore.ShouldBeNull();
        essay.FirstResult.ShouldBeNull();
        essay.LatestScore.Value.ShouldBe(70);
    }
}
