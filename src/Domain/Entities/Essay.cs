using System.ComponentModel.DataAnnotations;
using Domain.Utility.Essay;

namespace Domain.Entities;

// A piece of writing for a task, with its drafts and their reviews. It may belong to a material (and goes with it),
// or stand alone. Essays used to be notes of type "essay"; a migrated one points to its note
public class Essay
{
    public const int MaxTitleLength = 200;
    public const int MaxTaskLength = 2000;

    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid? MaterialId { get; set; }
    public Material? Material { get; set; }

    [MaxLength(MaxTitleLength)]
    public required string Title { get; set; }
    // Code of the language the essay is written in ("de", "nb", "en-GB"); null only for a migrated essay of
    // which the language could not be told
    [MaxLength(8)]
    public string? Language { get; set; }
    // CEFR level aimed at, A1-C2
    [MaxLength(2)]
    public string? Level { get; set; }
    public EssayTaskType TaskType { get; set; }
    // The exam it is written for, like "Ielts/B2/Letter"; null is a general essay
    [MaxLength(32)]
    public string? Format { get; set; }
    // The task text, copied from the topic so a changed topic never changes an old essay
    [MaxLength(MaxTaskLength)]
    public string? Task { get; set; }
    public Guid? PromptId { get; set; }
    public EssayPrompt? Prompt { get; set; }
    // Targets of the task, copied from the topic or the exam
    public int? MinWords { get; set; }
    public int? MaxWords { get; set; }
    public int? TimeLimitMinutes { get; set; }

    public EssayStatus Status { get; set; }

    // The essay note this essay was made from, and that note's UpdatedAt when it was last copied
    public Guid? LegacyNoteId { get; set; }
    public DateTime? LegacyNoteUpdatedAt { get; set; }

    public ICollection<EssayDraft> Drafts { get; set; } = new List<EssayDraft>();

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
