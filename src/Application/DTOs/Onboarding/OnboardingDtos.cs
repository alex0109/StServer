using Application.DTOs.Library;
using Domain.Utility.Material;
using Domain.Utility.Onboarding;

namespace Application.DTOs.Onboarding;

// The answers as they are so far; each save sends all of them
public class OnboardingAnswersDto
{
    public int Step { get; set; }
    public OnboardingSubject? Subject { get; set; }
    public string? TargetLanguage { get; set; }
    public string? NativeLanguage { get; set; }
    public OnboardingGoal? Goal { get; set; }
    public string? ExamFormat { get; set; }
    public DateOnly? ExamDate { get; set; }
    public string? Level { get; set; }
}

public class OnboardingStateDto : OnboardingAnswersDto
{
    // Off for this user: the client shows nothing of it
    public bool Enabled { get; set; }
    // A new user: the questionnaire opens by itself
    public bool ShowFlow { get; set; }
    // Someone who already studies: a card on Today offers it
    public bool ShowCard { get; set; }
    public bool HasMaterial { get; set; }
    public Guid? MaterialId { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime? SkippedAt { get; set; }
    public DateTime? CardDismissedAt { get; set; }
}

public class OnboardingRecommendationsDto
{
    public List<LibraryItemSummaryDto> Items { get; set; } = [];
    // What to make from a template when nothing in the library fits
    public MaterialType TemplateType { get; set; }
    // The learner has a material already: the step can be left out
    public bool HasMaterial { get; set; }
}

public class OnboardingSetupDto
{
    // A library material to start with, or else a new material of this type
    public Guid? LibraryItemId { get; set; }
    public MaterialType? MaterialType { get; set; }
    public string? Title { get; set; }
    // Made by the client once: a retried setup makes nothing twice
    public Guid? RequestId { get; set; }
}

public class OnboardingSetupResultDto
{
    public Guid MaterialId { get; set; }
    public bool FromLibrary { get; set; }
    public MaterialFirstScreen? FirstScreen { get; set; }
    public Guid? StartNoteId { get; set; }
    public Guid? StartDictionaryId { get; set; }
    // The exam date became the material's deadline
    public bool DeadlineSet { get; set; }
}

public class OnboardingCountDto
{
    public required string Key { get; set; }
    public int Count { get; set; }
}

// Counts only, never who answered what
public class OnboardingStatsDto
{
    public int Started { get; set; }
    public int Completed { get; set; }
    public int Skipped { get; set; }
    public int CardsDismissed { get; set; }
    public List<OnboardingCountDto> BySubject { get; set; } = [];
    public List<OnboardingCountDto> ByLanguage { get; set; } = [];
    public List<OnboardingCountDto> ByGoal { get; set; } = [];
    public List<OnboardingCountDto> ByLevel { get; set; } = [];
    public List<OnboardingCountDto> ByExam { get; set; } = [];
}
