using Application.Onboarding;
using Domain.Entities;
using Domain.Utility.Material;
using Domain.Utility.Onboarding;
using Shouldly;
using Xunit;

namespace UnitTests.Onboarding;

public class OnboardingRecommenderTests
{
    private static LibraryItem Item(string title, string? language, string? level = null, string? exam = null, int imports = 0) => new()
    {
        Id = Guid.NewGuid(), Title = title, Type = MaterialType.course, AuthorNickname = "a", AuthorUserId = Guid.NewGuid(),
        Snapshot = System.Text.Json.JsonDocument.Parse("{}"), PublishedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        Language = language, Level = level, ExamFormat = exam, ImportsCount = imports,
    };

    private static OnboardingProfile Answers(string? language = "nb", string? level = null, string? exam = null,
        OnboardingSubject subject = OnboardingSubject.Language) => new()
    {
        UserId = Guid.NewGuid(), Subject = subject, TargetLanguage = language, Level = level, ExamFormat = exam,
        Goal = exam is null ? OnboardingGoal.Personal : OnboardingGoal.Exam,
    };

    [Fact]
    public void OnlyTheLanguageLearnt_IsOffered_AtMostThree()
    {
        var items = new[]
        {
            Item("nb 1", "nb"), Item("nb 2", "nb"), Item("nb 3", "nb"), Item("nb 4", "nb"), Item("de", "de"), Item("none", null),
        };

        var picked = OnboardingRecommender.Pick(Answers(), items);

        picked.Count.ShouldBe(3);
        picked.ShouldAllBe(x => x.Language == "nb");
    }

    [Fact]
    public void TheExam_ComesFirst_ThenTheLevel_ThenHowOftenItWasAdded()
    {
        var exam = Item("Norskprøve", "nb", "B1", "Norskprove");
        var level = Item("A2 course", "nb", "A2", imports: 1);
        var popular = Item("Popular", "nb", imports: 100);
        var far = Item("C2 course", "nb", "C2", imports: 500);

        var picked = OnboardingRecommender.Pick(Answers(level: "A2", exam: "Norskprove"), [far, popular, level, exam]);

        picked.Select(x => x.Title).ShouldBe(["Norskprøve", "A2 course", "Popular"]);
    }

    [Fact]
    public void NoLevel_MeansAnyLevel()
    {
        var picked = OnboardingRecommender.Pick(Answers(level: null), [Item("C1", "nb", "C1", imports: 5), Item("A1", "nb", "A1")]);

        picked.Select(x => x.Title).ShouldBe(["C1", "A1"]);
    }

    [Theory]
    [InlineData(OnboardingSubject.Programming)]
    [InlineData(OnboardingSubject.School)]
    public void OtherSubjects_GetNoLibraryMaterials(OnboardingSubject subject)
    {
        OnboardingRecommender.Pick(Answers(subject: subject), [Item("nb", "nb")]).ShouldBeEmpty();
    }

    [Fact]
    public void AnotherLanguage_GetsNothing()
    {
        OnboardingRecommender.Pick(Answers(language: "other"), [Item("other", "other")]).ShouldBeEmpty();
    }

    [Theory]
    [InlineData(OnboardingSubject.Language, MaterialType.course)]
    [InlineData(OnboardingSubject.Exam, MaterialType.test)]
    [InlineData(OnboardingSubject.School, MaterialType.lecture)]
    [InlineData(OnboardingSubject.Programming, MaterialType.practice)]
    [InlineData(OnboardingSubject.Other, MaterialType.article)]
    public void EachSubject_HasATemplate(OnboardingSubject subject, MaterialType type)
    {
        OnboardingRecommender.TemplateType(Answers(subject: subject)).ShouldBe(type);
    }
}
