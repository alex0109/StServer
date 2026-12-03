namespace Application.WordExercises;

public class WordExercisesOptions
{
    public const string SectionName = "WordExercises";

    // A check that takes longer is stopped and gives its units back
    public int TimeoutSeconds { get; set; } = 15;
    public int MaxChars { get; set; } = Domain.Entities.WordExerciseAttempt.MaxAnswerLength;
}
