using System.ComponentModel.DataAnnotations;
using Domain.Utility.Question;

namespace Domain.Entities;

public class Question
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public ICollection<Result> Results { get; set; } = new List<Result>();
    public Guid MaterialId { get; set; }
    public Material Material { get; set; } = null!;
    public Guid? NoteId { get; set; }
    public Note? Note { get; set; }
    public Guid? DictionaryEntryId { get; set; }
    public DictionaryEntry? DictionaryEntry { get; set; }
    // The essay correction this card was made from; the card stays when the essay goes
    public Guid? SourceCorrectionId { get; set; }
    public EssayCorrection? SourceCorrection { get; set; }
    [MaxLength(100)]
    public required string Title { get; set; }
    [MaxLength(1000)] 
    public string? Answer { get; set; }
    public QuestionType QuestionType  { get; set; }
    public ICollection<Option> Options { get; set; } = new List<Option>();
    public QuestionDifficulty QuestionDifficulty { get; set; }
    public string? Explanation { get; set; }
    // Second of the material's video where the answer is; set for questions made from its subtitles
    public int? VideoSeconds { get; set; }
    public int Version { get; set; } = 1;
    // Key of the element in the source the copy follows (library snapshot or material); null for the user's own rows
    public Guid? SourceKey { get; set; }
    public bool IsActive { get; set; } = true;
    public required DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? DeletedAt { get; set; }
    // Spaced repetition of the question, personal: never copied with the material
    public QuestionProgress? Progress { get; set; }
    public ICollection<QuestionReview> Reviews { get; set; } = new List<QuestionReview>();
}