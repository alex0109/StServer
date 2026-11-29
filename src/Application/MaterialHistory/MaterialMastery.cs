using Domain.Utility.Flashcard;
using Domain.Utility.Review;

namespace Application.MaterialHistory;

// Something of a material that is learnt: a question (weighted by difficulty, like attempt scores) or a word
public sealed record MasteryItem(
    Guid ItemId,
    bool IsWord,
    int Weight,
    DateTime CreatedAt,
    FlashcardState? CurrentState,
    double? CurrentStability);

// One line of an item's FSRS log with the card state before it
public sealed record ItemReview(
    Guid ItemId,
    Guid ReviewId,
    DateTime ReviewedAt,
    ReviewRating Rating,
    FlashcardState PrevState,
    double PrevStability);

public readonly record struct CardState(DateTime At, FlashcardState State, double Stability);

// The only definitions of "mastered", "word learned" and mastery %. They read the FSRS logs, which undo,
// accepted answers and algorithm switches keep right, so history agrees with what the scheduler knows
public static class MaterialMastery
{
    // Graduated from learning and expected to be remembered for a week
    public const double MasteredStabilityDays = 7;

    public static bool IsMastered(FlashcardState state, double stability) =>
        state == FlashcardState.Review && stability >= MasteredStabilityDays;

    // The card after each review, oldest first. A review's "after" is the next review's "before";
    // after the last one it is the card as it is now. A progress reset is a review too, leaving a new card
    public static List<CardState> Timeline(MasteryItem item, IEnumerable<ItemReview> reviews)
    {
        var ordered = reviews
            .Where(x => x.ItemId == item.ItemId)
            .OrderBy(x => x.ReviewedAt)
            .ThenBy(x => x.ReviewId)
            .ToList();

        var timeline = new List<CardState>(ordered.Count);

        for (var i = 0; i < ordered.Count; i++)
        {
            timeline.Add(i + 1 < ordered.Count
                ? new CardState(ordered[i].ReviewedAt, ordered[i + 1].PrevState, ordered[i + 1].PrevStability)
                : new CardState(ordered[i].ReviewedAt, item.CurrentState ?? FlashcardState.New, item.CurrentStability ?? 0));
        }

        return timeline;
    }

    // The card just before the moment; never reviewed before it is a new card
    public static CardState? StateBefore(IReadOnlyList<CardState> timeline, DateTime moment)
    {
        CardState? last = null;
        foreach (var state in timeline)
        {
            if (state.At >= moment) break;
            last = state;
        }

        return last;
    }

    // First time the card reached the bar. It stays learned even if forgotten later: counts never go back
    public static DateTime? LearnedAt(IReadOnlyList<CardState> timeline)
    {
        foreach (var state in timeline)
        {
            if (IsMastered(state.State, state.Stability)) return state.At;
        }

        return null;
    }

    // Weighted share of the items there were at the moment that were mastered then, 0 to 100.
    // Items never studied count too: a big material is not mastered by learning a tenth of it
    public static double PercentAt(IReadOnlyList<(MasteryItem Item, List<CardState> Timeline)> items, DateTime moment)
    {
        var total = 0;
        var mastered = 0;

        foreach (var (item, timeline) in items)
        {
            if (item.CreatedAt >= moment) continue;

            total += item.Weight;
            if (StateBefore(timeline, moment) is { } state && IsMastered(state.State, state.Stability))
                mastered += item.Weight;
        }

        return total == 0 ? 0 : Math.Round(mastered * 100.0 / total, 1);
    }
}
