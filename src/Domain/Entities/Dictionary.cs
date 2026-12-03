using System.ComponentModel.DataAnnotations;
using Domain.Entities;

namespace Domain.Entities;

public class Dictionary
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public Guid MaterialId { get; set; }
    public Material Material { get; set; } = null!;
    [MaxLength(70)]
    public required string Title { get; set; }
    [MaxLength(500)]
    public string? Description { get; set; }
    // Key of the element in the source the copy follows (library snapshot or material); null for the user's own rows
    public Guid? SourceKey { get; set; }
    // The language the words are in, as a code; null means the study language of the profile. The learner's own
    // setting, also in a locked copy
    [MaxLength(8)]
    public string? Language { get; set; }
    public ICollection<DictionaryEntry> Entries { get; set; } = new List<DictionaryEntry>();
    public ICollection<FlashcardSession> FlashcardSessions { get; set; } = new List<FlashcardSession>();
    public required DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}