namespace Domain.Utility.Share;

// Stored as numbers, never renamed or reused
public enum ShareCardTemplate
{
    // Where the material started and where it is now
    ThenVsNow = 0,
    // One milestone reached
    Milestone = 1,
    // A calendar month of study on the chosen materials
    MonthlyRecap = 2,
    // A calendar year of it: "2026 in Studytracker"
    YearRecap = 3,
    // One essay: its first reviewed score and its latest, scores only, never its text
    EssayProgress = 4,
}
