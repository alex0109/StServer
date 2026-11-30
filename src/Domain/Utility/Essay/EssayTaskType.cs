namespace Domain.Utility.Essay;

// What kind of text the essay is. Stored as numbers: new values are only ever appended
public enum EssayTaskType
{
    // An opinion or discussion essay
    Essay = 0,
    FormalLetter = 1,
    InformalLetter = 2,
    Description = 3,
    Other = 4,
}
