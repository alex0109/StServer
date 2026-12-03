using Application.Evaluators;
using Application.Languages;
using Domain.Utility.Flashcard;
using Shouldly;

namespace UnitTests.Evaluators;

public class WordTypingEvaluatorTests
{
    private static readonly WordTypingOptions Options = new();
    private static readonly LanguageRule? German = LanguageRules.For("de");
    private static readonly LanguageRule? Norwegian = LanguageRules.For("nb");

    private static TypingResult Check(string expected, string? typed, LanguageRule? rule = null, params string[] alternatives) =>
        WordTypingEvaluator.Evaluate(expected, typed, alternatives, rule, Options);

    [Fact]
    public void Exact_IsCorrect_AlsoWithExtraSpaces()
    {
        Check("der Hund", "  der   Hund ", German).ShouldBe(new TypingResult(ExerciseVerdict.Correct, TypingReason.Exact, "der Hund", [], null));
    }

    [Fact]
    public void ComposedAndDecomposedLetters_AreTheSame()
    {
        // "ü" as one letter and as u + combining diaeresis
        Check("Tür", "Tür", German).Verdict.ShouldBe(ExerciseVerdict.Correct);
    }

    [Fact]
    public void AMissingAccent_IsAlmost_AndMarksTheLetter()
    {
        var result = Check("brød", "brod", Norwegian);

        result.Verdict.ShouldBe(ExerciseVerdict.Almost);
        result.Reason.ShouldBe(TypingReason.Diacritics);
        result.Highlight.ShouldBe([2]);
    }

    [Theory]
    [InlineData("Straße", "Strasse")]
    [InlineData("Straße", "strasse")]
    public void SsForEszett_IsCorrectInGerman(string expected, string typed)
    {
        Check(expected, typed, German).Verdict.ShouldBe(ExerciseVerdict.Correct);
    }

    [Fact]
    public void SsForEszett_WithoutTheLanguage_IsOnlyAlmost()
    {
        Check("Straße", "Strasse").Verdict.ShouldBe(ExerciseVerdict.Almost);
    }

    [Fact]
    public void OnlyTheCapitals_IsCorrect_WithTheGermanNounHint()
    {
        var result = Check("der Hund", "der hund", German);

        result.Verdict.ShouldBe(ExerciseVerdict.Correct);
        result.Reason.ShouldBe(TypingReason.Casing);
        result.Hint.ShouldBe("nouns_capitalized");
        Check("Oslo", "oslo", Norwegian).Hint.ShouldBeNull();
    }

    [Fact]
    public void TheRightWordWithAnotherArticle_IsAlmost()
    {
        var wrong = Check("der Hund", "die Hund", German);
        wrong.Verdict.ShouldBe(ExerciseVerdict.Almost);
        wrong.Reason.ShouldBe(TypingReason.WrongArticle);
        wrong.Highlight.ShouldBe([0, 1, 2]);

        Check("der Hund", "Hund", German).Reason.ShouldBe(TypingReason.MissingArticle);
    }

    [Fact]
    public void ASmallTypo_IsAlmost_ButNeverInShortWords()
    {
        Check("Fahrrad", "Fahrad", German).Verdict.ShouldBe(ExerciseVerdict.Almost);
        // One of the two r's is the missing one: either is a fair mark
        Check("Fahrrad", "Fahrad", German).Highlight.Single().ShouldBeInRange(3, 4);
        // Three letters: "Hut" and "Hat" are two words
        Check("Hut", "Hat", German).Verdict.ShouldBe(ExerciseVerdict.Wrong);
    }

    [Fact]
    public void AnAlternative_IsCorrect()
    {
        var result = Check("melk", "mjølk", Norwegian, "mjølk");

        result.Verdict.ShouldBe(ExerciseVerdict.Correct);
        result.Reason.ShouldBe(TypingReason.Equivalent);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void NothingTyped_IsWrong(string? typed)
    {
        Check("Hund", typed, German).Reason.ShouldBe(TypingReason.Empty);
    }

    [Fact]
    public void AnotherWord_IsWrong_AndShowsTheRightOne()
    {
        var result = Check("der Tisch", "der Stuhl", German);

        result.Verdict.ShouldBe(ExerciseVerdict.Wrong);
        result.Expected.ShouldBe("der Tisch");
    }

    [Fact]
    public void WithoutAnyLanguage_TheGeneralCheckStillWorks()
    {
        Check("café", "cafe").Verdict.ShouldBe(ExerciseVerdict.Almost);
        Check("Haus", "haus").Verdict.ShouldBe(ExerciseVerdict.Correct);
    }
}
