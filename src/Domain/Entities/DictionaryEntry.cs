using System.ComponentModel.DataAnnotations;
using Domain.Utility.Dictionary;

namespace Domain.Entities;

public class DictionaryEntry
{
    public Guid Id { get; set; }
    public Guid DictionaryId { get; set; }
    public Dictionary Dictionary { get; set; } = null!;
    [MaxLength(200)]
    public required string Term { get; set; }
    [MaxLength(200)]
    public required string Translation { get; set; }
    [MaxLength(200)]
    public string? Transcription { get; set; }
    public PartOfSpeech? PartOfSpeech { get; set; }
    // Learnt together with a noun (der, la, en); nouns only, other words have none
    [MaxLength(20)]
    public string? Article { get; set; }
    [MaxLength(300)]
    public string? GrammarInfo { get; set; }
    [MaxLength(500)]
    public string? Example { get; set; }
    [MaxLength(500)]
    public string? ExampleTranslation { get; set; }
    [MaxLength(1000)]
    public string? Note { get; set; }
    public List<string> Synonyms { get; set; } = [];
    // Other spellings accepted when the word is typed, e.g. Norwegian variants; the learner's own, also in a copy
    public List<string> Alternatives { get; set; } = [];
    public int Position { get; set; }
    // Key of the element in the source the copy follows (library snapshot or material); null for the user's own rows
    public Guid? SourceKey { get; set; }
    public bool IsArchived { get; set; }
    public Question? Question { get; set; }
    // The essay correction this word was added from; the word stays when the essay goes
    public Guid? SourceCorrectionId { get; set; }
    public EssayCorrection? SourceCorrection { get; set; }
    public DictionaryEntryProgress? Progress { get; set; }
    public ICollection<FlashcardReview> Reviews { get; set; } = new List<FlashcardReview>();
    public required DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}