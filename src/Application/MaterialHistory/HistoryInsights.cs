using Application.Essays;
using Application.Statistics;

namespace Application.MaterialHistory;

public sealed record HardWord(Guid EntryId, int Misses, int Answers);

public sealed record EssayText(int WordCount, int UniqueWords);

// Small readings of a material's history that have one rule each
public static class HistoryInsights
{
    public const int HardestWordsMinAnswers = 3;
    public const int HardestWordsCount = 5;

    // Same reading of the buttons as the flashcard statistics (FlashcardAnswers): "don't know" is a miss.
    // Only words answered a few times say anything; equal misses, fewer answers is harder
    public static List<HardWord> HardestWords(IEnumerable<ItemReview> wordReviews) =>
        wordReviews
            .Select(x => (x.ItemId, Answer: FlashcardAnswers.FromRating(x.Rating)))
            .Where(x => x.Answer is not null)
            .GroupBy(x => x.ItemId)
            .Select(g => new HardWord(g.Key, g.Count(x => x.Answer == FlashcardAnswer.DontKnow), g.Count()))
            .Where(x => x.Answers >= HardestWordsMinAnswers && x.Misses > 0)
            .OrderByDescending(x => x.Misses)
            .ThenBy(x => x.Answers)
            .Take(HardestWordsCount)
            .ToList();

    // Words as the essay check counts them; unique ones without case and the punctuation around them
    public static EssayText Essay(string text)
    {
        var words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Trim().Trim(Punctuation).ToLowerInvariant())
            .Where(x => x.Any(char.IsLetterOrDigit))
            .ToList();

        return new EssayText(EssayRules.CountWords(text), words.Distinct().Count());
    }

    private static readonly char[] Punctuation =
        ['.', ',', ';', ':', '!', '?', '"', '\'', '(', ')', '[', ']', '«', '»', '“', '”', '„', '—', '–', '-', '…'];
}
