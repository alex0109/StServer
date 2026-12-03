using Domain.Utility.Review;

namespace Domain.Utility.Flashcard;

// How a word was practised. Stored with every review, so statistics and groups can tell them apart
public enum FlashcardExercise
{
    // Turned over and rated by the learner
    Card = 0,
    // The word typed and checked by the server
    Typing = 1,
    // A sentence with the word, checked by AI
    Sentence = 2,
    // The word's meaning in the learner's own words, checked by AI
    Definition = 3,
}

// What a session asks for: cards, typing, or both by how well each word is known
public enum SessionExercise
{
    Cards = 0,
    Typing = 1,
    // New and learning words as cards, words already known (FSRS "review") typed, well-known ones with AI
    Mixed = 2,
    // A sentence and a definition in turns, for every word; typing when AI can't be used
    Ai = 3,
}

// The server's verdict on a checked answer; none for a card the learner rated
public enum ExerciseVerdict
{
    Correct = 0,
    Almost = 1,
    Wrong = 2,
}

public static class ExerciseChooser
{
    // From this stability (days a word is expected to stay remembered) a known word is ready for AI exercises
    public const double WellKnownStability = 21;

    // position: the word's place in the session, so the AI exercises take turns
    public static FlashcardExercise For(
        SessionExercise session, FlashcardState? state, double? stability = null, bool aiAvailable = false, int position = 0) => session switch
    {
        SessionExercise.Typing => FlashcardExercise.Typing,
        SessionExercise.Ai => aiAvailable ? AiExercise(position) : FlashcardExercise.Typing,
        SessionExercise.Mixed when state == FlashcardState.Review && aiAvailable && stability >= WellKnownStability => AiExercise(position),
        SessionExercise.Mixed when state == FlashcardState.Review => FlashcardExercise.Typing,
        _ => FlashcardExercise.Card,
    };

    public static bool IsAi(FlashcardExercise exercise) => exercise is FlashcardExercise.Sentence or FlashcardExercise.Definition;

    private static FlashcardExercise AiExercise(int position) =>
        position % 2 == 0 ? FlashcardExercise.Sentence : FlashcardExercise.Definition;
}

public static class ExerciseVerdicts
{
    // "Almost" is a word the learner nearly knew: hard, not forgotten
    public static ReviewRating Rating(ExerciseVerdict verdict) => verdict switch
    {
        ExerciseVerdict.Correct => ReviewRating.Good,
        ExerciseVerdict.Almost => ReviewRating.Hard,
        _ => ReviewRating.Again,
    };
}
