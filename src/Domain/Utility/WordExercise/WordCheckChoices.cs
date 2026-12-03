namespace Domain.Utility.WordExercise;

// What AI said about a sentence or a definition
public enum WordCheckVerdict
{
    Correct = 0,
    // The word is used rightly but with small mistakes, or the meaning is close but not quite
    Partly = 1,
    Incorrect = 2,
    // Not written in the language asked for: not graded, the learner tries again
    WrongLanguage = 3,
}

// The language a definition is written in
public enum AnswerLanguage
{
    // The language of the word
    Target = 0,
    // The learner's own language
    Native = 1,
}

public enum WordCheckStatus
{
    // Being checked; a second request with the same id waits for this one
    Pending = 0,
    Done = 1,
    // No answer from AI: nothing was charged, the same id may be sent again
    Failed = 2,
}
