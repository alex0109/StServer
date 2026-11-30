using Application.Essays;
using Shouldly;

namespace UnitTests.Essays;

// The one word count of the app; the client mirrors these cases in entities/essay/lib/word-count.ts
public class EssayRulesTests
{
    [Theory]
    [InlineData("", 0)]
    [InlineData("   \n  ", 0)]
    [InlineData("Ich wohne in Oslo.", 4)]
    [InlineData("e-mail well-known Arbeits-markt", 3)]
    [InlineData("don't l'homme z.B. it's", 4)]
    [InlineData("2026 10 000", 3)]
    [InlineData("a – b ... c", 3)]
    [InlineData("Linje en\nlinje to\n\nny avsnitt", 6)]
    [InlineData("Grüße, æøå!", 2)]
    public void Words_AreRunsWithALetterOrDigit(string text, int words) =>
        EssayRules.CountWords(text).ShouldBe(words);

    [Fact]
    public void Levels_AndTargets()
    {
        EssayRules.IsLevel("B2").ShouldBeTrue();
        EssayRules.IsLevel("b2").ShouldBeFalse();
        EssayRules.IsLevel("D1").ShouldBeFalse();
        EssayRules.TargetWords("B1").ShouldBe((100, 150));
        EssayRules.TargetWords(null).ShouldBeNull();
    }

    [Fact]
    public void Hash_IgnoresUnicodeFormAndLineEndings()
    {
        EssayText.Hash("Grüße\r\nzwei").ShouldBe(EssayText.Hash("Grüße\nzwei"));
        EssayText.Hash("a").ShouldNotBe(EssayText.Hash("b"));
    }

    [Theory]
    [InlineData("Norwegian", "nb")]
    [InlineData("norsk", "nb")]
    [InlineData("Deutsch", "de")]
    [InlineData("English", "en-GB")]
    [InlineData("en-GB", "en-GB")]
    [InlineData("Klingon", null)]
    [InlineData(null, null)]
    public void StudyLanguageNames_MapToEssayLanguages(string? name, string? code) =>
        EssayLanguages.FromName(name).ShouldBe(code);
}
