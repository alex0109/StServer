namespace Domain.Utility.Activity;

// Values are stored as numbers: new kinds only ever get new numbers, none is reused
public enum MaterialActivityType
{
    // An answer in an attempt; changing it later adds nothing
    QuestionAnswered = 0,
    // A question answered in the "Today" queue
    QuestionReviewed = 1,
    // A word card answered, in a dictionary session or in "Today"
    FlashcardReviewed = 2,
    // A word the user added, by hand or by AI generation; words copied with a material are not
    WordAdded = 3,
    // A note the user created, of any type; notes copied with a material are not
    NoteCreated = 4,
    // An AI check of an essay, the only "submit" an essay has
    EssayChecked = 5,
    // The status became "finished"
    MaterialCompleted = 6,
    // The status left "finished"
    MaterialReopened = 7,
}
