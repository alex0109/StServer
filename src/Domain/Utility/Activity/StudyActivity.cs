namespace Domain.Utility.Activity;

// What makes a day of study on a material, everywhere groups count days: answering a question, a review in
// "Today", a flashcard, or an essay sent for checking. Adding words or notes and changing the status don't
public static class StudyActivity
{
    public static bool CountsAsStudy(MaterialActivityType type) => type is MaterialActivityType.QuestionAnswered
        or MaterialActivityType.QuestionReviewed
        or MaterialActivityType.FlashcardReviewed
        or MaterialActivityType.EssayChecked;

    // An answer to something that can be right or wrong: the only kind that earns points beyond the day
    public static bool IsAnswer(MaterialActivityType type) => type is MaterialActivityType.QuestionAnswered
        or MaterialActivityType.QuestionReviewed
        or MaterialActivityType.FlashcardReviewed;

    public static readonly MaterialActivityType[] Types =
    [
        MaterialActivityType.QuestionAnswered,
        MaterialActivityType.QuestionReviewed,
        MaterialActivityType.FlashcardReviewed,
        MaterialActivityType.EssayChecked,
    ];
}
