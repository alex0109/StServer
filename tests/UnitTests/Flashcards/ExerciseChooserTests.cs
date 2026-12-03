using Domain.Utility.Flashcard;
using Domain.Utility.Review;
using Shouldly;
using Xunit;

namespace UnitTests.Flashcards;

public class ExerciseChooserTests
{
    [Theory]
    [InlineData(SessionExercise.Cards, null, FlashcardExercise.Card)]
    [InlineData(SessionExercise.Cards, FlashcardState.Review, FlashcardExercise.Card)]
    [InlineData(SessionExercise.Typing, null, FlashcardExercise.Typing)]
    [InlineData(SessionExercise.Typing, FlashcardState.Learning, FlashcardExercise.Typing)]
    // Mixed: a word the learner already knows is typed, everything else is a card
    [InlineData(SessionExercise.Mixed, null, FlashcardExercise.Card)]
    [InlineData(SessionExercise.Mixed, FlashcardState.New, FlashcardExercise.Card)]
    [InlineData(SessionExercise.Mixed, FlashcardState.Learning, FlashcardExercise.Card)]
    [InlineData(SessionExercise.Mixed, FlashcardState.Relearning, FlashcardExercise.Card)]
    [InlineData(SessionExercise.Mixed, FlashcardState.Review, FlashcardExercise.Typing)]
    public void Mixed_TypesOnlyKnownWords(SessionExercise session, FlashcardState? state, FlashcardExercise expected)
    {
        ExerciseChooser.For(session, state).ShouldBe(expected);
    }

    [Theory]
    [InlineData(ExerciseVerdict.Correct, ReviewRating.Good)]
    [InlineData(ExerciseVerdict.Almost, ReviewRating.Hard)]
    [InlineData(ExerciseVerdict.Wrong, ReviewRating.Again)]
    public void Verdict_GivesTheRating(ExerciseVerdict verdict, ReviewRating rating)
    {
        ExerciseVerdicts.Rating(verdict).ShouldBe(rating);
    }
}
