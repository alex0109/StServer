namespace Domain.Utility.Share;

// What of a material's history may be shown to others. A share card keeps the ones its author turned on;
// a future study group can keep the same kind of list. Stored as numbers, never renamed or reused
public enum HistoryMetric
{
    MaterialTitle = 0,
    Wreath = 1,
    TimeSpent = 2,
    Sessions = 3,
    ActiveDays = 4,
    Streak = 5,
    WordsLearned = 6,
    WordsAdded = 7,
    Mastery = 8,
    Answers = 9,
    EssayScore = 10,
    // Recaps: the word answered most often in the period, and the one missed most
    MostReviewedWord = 11,
    HardestWord = 12,
}
