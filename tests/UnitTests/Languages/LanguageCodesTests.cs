using Application.Ai;
using Application.Languages;
using Domain.Entities;
using Shouldly;

namespace UnitTests.Languages;

public class LanguageCodesTests
{
    [Theory]
    [InlineData("nb", "nb")]
    [InlineData("Norwegian", "nb")]
    [InlineData("  norsk ", "nb")]
    [InlineData("німецька", "de")]
    [InlineData("Deutsch", "de")]
    [InlineData("English", "en-GB")]
    [InlineData("en-GB", "en-GB")]
    [InlineData("other", "other")]
    [InlineData("OTHER", "other")]
    [InlineData("Klingon", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Normalize_TurnsKnownNamesIntoCodes_AndNothingElse(string? value, string? code)
    {
        LanguageCodes.Normalize(value).ShouldBe(code);
    }

    [Fact]
    public void TheList_IsTheExplanationLanguages_AndOther()
    {
        LanguageCodes.All.ShouldContain("uk");
        LanguageCodes.All.ShouldContain("nb");
        LanguageCodes.All.Last().ShouldBe(LanguageCodes.Other);
        LanguageCodes.IsKnown("other").ShouldBeTrue();
        LanguageCodes.IsKnown("Norwegian").ShouldBeFalse();
    }

    [Fact]
    public void Prompts_GetTheLanguagesName_NeverTheCode()
    {
        LanguageCodes.PromptName("uk").ShouldBe("Ukrainian");
        LanguageCodes.PromptName(LanguageCodes.Other).ShouldBeNull();
    }

    [Fact]
    public async Task Translations_GoIntoTheNativeLanguageByName()
    {
        var profile = new UserProfile { UserId = Guid.NewGuid(), InterfaceLanguage = "en-GB", NativeLanguage = "uk", CreatedAt = DateTime.UtcNow };

        (await AiTranslationLanguage.ResolveAsync(null, profile)).ShouldBe("Ukrainian");

        // "Other" has no name: the interface language takes over
        profile.NativeLanguage = LanguageCodes.Other;
        (await AiTranslationLanguage.ResolveAsync(null, profile)).ShouldBe("English");
    }
}
