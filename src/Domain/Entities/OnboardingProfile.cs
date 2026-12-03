using System.ComponentModel.DataAnnotations;
using Domain.Utility.Onboarding;

namespace Domain.Entities;

// The learner's answers to "set Studytracker up for you", one row per user. Nothing here changes their
// materials later: the answers only choose the first one
public class OnboardingProfile
{
    public Guid UserId { get; set; }
    // The questionnaire's version, so a later one can ask again
    public int Version { get; set; } = 1;
    // Where they stopped, to go on from there
    public int Step { get; set; }
    public OnboardingSubject? Subject { get; set; }
    // Language codes, as in the profile
    [MaxLength(8)]
    public string? TargetLanguage { get; set; }
    [MaxLength(8)]
    public string? NativeLanguage { get; set; }
    public OnboardingGoal? Goal { get; set; }
    // An EssayExam name
    [MaxLength(16)]
    public string? ExamFormat { get; set; }
    public DateOnly? ExamDate { get; set; }
    // A1–C2; null is "I don't know" or not a language
    [MaxLength(4)]
    public string? Level { get; set; }
    // The material chosen or made for the first session, so doing it again opens the same one
    public Guid? MaterialId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime? SkippedAt { get; set; }
    // The "set it up for you" card on Today was closed
    public DateTime? CardDismissedAt { get; set; }
}
