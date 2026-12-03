using Application.DTOs.Dictionary;
using Domain.Utility.Flashcard;

namespace Application.DTOs.Flashcard;

public class FlashcardSessionResponseDto
{
    public Guid Id { get; set; }
    // Null for a session of the whole "Today" queue
    public Guid? DictionaryId { get; set; }
    public FlashcardSessionScope Scope { get; set; }
    public FlashcardSessionMode Mode { get; set; }
    public int CardsTotal { get; set; }
    public List<DictionaryEntryResponseDto> Cards { get; set; } = [];
    public SessionExercise Exercise { get; set; }
    // How each card is practised in this session, by entry id
    public Dictionary<Guid, FlashcardExercise> Exercises { get; set; } = [];
    // AI exercises were offered: quota, trial or allowed credits could pay for them when the session started
    public bool AiAvailable { get; set; }
    // The language a definition starts in: the learner's own up to A2 or without a level, the word's from B1
    public Domain.Utility.WordExercise.AnswerLanguage DefinitionLanguage { get; set; }
    // The learner's level for the words, from onboarding or the library material; null when unknown
    public string? Level { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
}
