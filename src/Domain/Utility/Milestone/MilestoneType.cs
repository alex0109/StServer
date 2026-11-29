namespace Domain.Utility.Milestone;

// Values are stored as numbers: new kinds only ever get new numbers, none is reused.
// The threshold of a milestone says which step of its kind it is
public enum MilestoneType
{
    // The first sitting on the material; threshold 1
    FirstSession = 0,
    // Days with study on the material: 7, 30, 100
    ActiveDays = 1,
    // Words added to its dictionaries, by hand or by AI: 50, 100, 250, 500
    WordsAdded = 2,
    // Words learned in flashcards: 50, 100, 250, 500
    WordsLearned = 3,
    // Essays checked: 1 (the first), 5, 10, 25
    Essays = 4,
    // Mastery %: 25, 50, 75, 100
    Mastery = 5,
    // Days in a row with study on the material: 3, 7, 14, 30, 60, 100
    Streak = 6,
    // Back after 14 days or more without it; repeats, the threshold is the local day number of the return
    Returned = 7,
    // The material was finished; threshold 1. Closes the wreath
    Completed = 8,
}
