using Application.Library;
using Domain.Entities;
using Domain.Utility.Material;
using Domain.Utility.Onboarding;

namespace Application.Onboarding;

// Which library materials fit the answers, and what kind of material to make when none does
public static class OnboardingRecommender
{
    public const int Shown = 3;

    // Only a language has library materials to match yet: the labels say what language and level they are
    public static List<LibraryItem> Pick(OnboardingProfile answers, IEnumerable<LibraryItem> items)
    {
        if (answers.Subject != OnboardingSubject.Language || answers.TargetLanguage is null
            || answers.TargetLanguage == Languages.LanguageCodes.Other)
            return [];

        return items
            .Where(x => x.Language == answers.TargetLanguage)
            .Select(x => (Item: x, Score: Score(answers, x)))
            .Where(x => x.Score >= 0)
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Item.ImportsCount)
            .ThenBy(x => x.Item.Title, StringComparer.Ordinal)
            .Take(Shown)
            .Select(x => x.Item)
            .ToList();
    }

    // The exam asked for counts most, then the level; another exam's material fits worse than a general one
    public static int Score(OnboardingProfile answers, LibraryItem item)
    {
        var score = 0;

        if (answers.ExamFormat is { } exam && item.ExamFormat is { } itemExam)
            score += string.Equals(exam, itemExam, StringComparison.OrdinalIgnoreCase) ? 4 : -1;

        if (LevelIndex(answers.Level) is int wanted && LevelIndex(item.Level) is int level)
        {
            var distance = Math.Abs(wanted - level);
            score += distance switch { 0 => 3, 1 => 1, _ => -2 };
        }

        return score + 2;
    }

    public static MaterialType TemplateType(OnboardingProfile answers) => answers.Subject switch
    {
        OnboardingSubject.Language => MaterialType.course,
        OnboardingSubject.Exam => MaterialType.test,
        OnboardingSubject.School => MaterialType.lecture,
        OnboardingSubject.Programming => MaterialType.practice,
        _ => MaterialType.article,
    };

    private static int? LevelIndex(string? level)
    {
        var index = Array.IndexOf(LibraryLabels.Levels, level);
        return index < 0 ? null : index;
    }
}
