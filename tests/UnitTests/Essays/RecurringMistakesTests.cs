using Application.Essays;
using Domain.Utility.Essay;
using Shouldly;

namespace UnitTests.Essays;

public class RecurringMistakesTests
{
    private static readonly DateTime Start = new(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc);

    private static ReviewedCorrectionRow Row(Guid essay, int day, string rule, string language = "de",
        EssayCorrectionCategory category = EssayCorrectionCategory.WordOrder) =>
        new(essay, language, Start.AddDays(day), Guid.NewGuid(), rule, category, "weil ich habe", "weil ich", "Verb am Ende.");

    [Fact]
    public void ARuleInThreeOfTheLastFiveEssays_IsRecurring_CountedOncePerEssay()
    {
        var essays = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToList();
        var rows = new List<ReviewedCorrectionRow>
        {
            Row(essays[0], 0, "de.word-order.subordinate-clause"),
            Row(essays[0], 0, "de.word-order.subordinate-clause"),
            Row(essays[2], 2, "de.word-order.subordinate-clause"),
            Row(essays[4], 4, "de.word-order.subordinate-clause"),
            Row(essays[1], 1, "de.case.dative", category: EssayCorrectionCategory.Grammar),
            Row(essays[3], 3, "de.case.dative", category: EssayCorrectionCategory.Grammar),
        };

        var found = RecurringMistakes.Find(rows, 5, 3);

        var mistake = found.ShouldHaveSingleItem();
        mistake.RuleCode.ShouldBe("de.word-order.subordinate-clause");
        mistake.Essays.ShouldBe(3);
        mistake.LastSeenAt.ShouldBe(Start.AddDays(4));
        mistake.Examples.Count.ShouldBe(RecurringMistakes.ExamplesShown);
        mistake.Examples[0].EssayId.ShouldBe(essays[4]);
    }

    [Fact]
    public void OnlyTheLastEssaysOfTheLanguageCount()
    {
        var old = Enumerable.Range(0, 3).Select(_ => Guid.NewGuid()).ToList();
        var recent = Enumerable.Range(0, 5).Select(_ => Guid.NewGuid()).ToList();
        var rows = old.Select((e, i) => Row(e, i, "de.case.dative"))
            .Concat(recent.Select((e, i) => Row(e, 10 + i, "de.spelling")))
            .ToList();

        // Three old essays with the dative are out of the window of five
        RecurringMistakes.Find(rows, 5, 3).Single().RuleCode.ShouldBe("de.spelling");
    }

    [Fact]
    public void OtherNeverCounts_AndLanguagesAreApart()
    {
        var rows = new List<ReviewedCorrectionRow>();
        for (var i = 0; i < 3; i++)
        {
            rows.Add(Row(Guid.NewGuid(), i, RuleTaxonomy.Other));
            rows.Add(Row(Guid.NewGuid(), i, "gen.spelling", language: i < 2 ? "fr" : "es"));
        }

        RecurringMistakes.Find(rows, 5, 3).ShouldBeEmpty();
    }

    [Fact]
    public void CardTitles_FitTheQuestionTitle()
    {
        var longFragment = new string('x', 300);

        foreach (var site in new[] { "uk", "en-GB", "nb", null })
            EssayLearningTexts.CardTitle(site, longFragment).Length.ShouldBeLessThanOrEqualTo(100);

        EssayLearningTexts.CardTitle("uk", "weil ich habe").ShouldBe("Виправ помилку: «weil ich habe»");
        EssayLearningTexts.MaterialTitle("nb", "de").ShouldBe("Fra essayene mine · Tysk");
        EssayLearningTexts.MaterialTitle(null, "en-GB").Length.ShouldBeLessThanOrEqualTo(70);
    }
}
