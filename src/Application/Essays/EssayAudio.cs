using System.Text;
using System.Text.RegularExpressions;

namespace Application.Essays;

// A correction as the corrected text needs it: where it is and what replaces it
public sealed record AppliedCorrection(int Start, int End, string Suggestion);

// Read aloud: the learner's own submitted text with the review's anchored corrections applied. Never a text the
// AI wrote: only the marked fragments change, everything else is the learner's
public static partial class EssayAudio
{
    public const int CharactersPerUnit = 2000;
    // One speech request stays well under the service's limits, as podcasts do
    public const int MaxCharactersPerRequest = 3500;

    public static string UserPrefix(Guid userId) => $"essays/{userId}/";

    // Private to the user, one recording per review: the same review is never voiced twice
    public static string Path(Guid userId, Guid reviewId) => $"{UserPrefix(userId)}{reviewId}.mp3";

    public static int Units(string text) => Math.Max(1, (int)Math.Ceiling(text.Length / (double)CharactersPerUnit));

    // Applied right to left, so earlier offsets stay true. A correction outside the text, or overlapping an earlier
    // one, is skipped, the earlier one wins as in the anchoring (which already keeps them apart: this only guards)
    public static string CorrectedText(string text, IEnumerable<AppliedCorrection> corrections)
    {
        var kept = new List<AppliedCorrection>();
        var end = 0;
        foreach (var correction in corrections.OrderBy(x => x.Start).ThenByDescending(x => x.End))
        {
            if (correction.Start < end || correction.Start > correction.End || correction.End > text.Length) continue;
            kept.Add(correction);
            end = correction.End;
        }

        var builder = new StringBuilder(text);
        foreach (var correction in Enumerable.Reverse(kept))
            builder.Remove(correction.Start, correction.End - correction.Start).Insert(correction.Start, correction.Suggestion);

        return builder.ToString();
    }

    // Pieces of at most MaxCharactersPerRequest, cut between sentences (a very long sentence between words)
    public static IReadOnlyList<string> Batches(string text, int max = MaxCharactersPerRequest)
    {
        var sentences = SentenceBreak().Split(text.Trim())
            .Select(x => x.Trim())
            .Where(x => x.Length > 0)
            .SelectMany(sentence => sentence.Length <= max ? [sentence] : ByWords(sentence, max));

        var batches = new List<string>();
        var current = new StringBuilder();
        foreach (var sentence in sentences)
        {
            if (current.Length > 0 && current.Length + 1 + sentence.Length > max)
            {
                batches.Add(current.ToString());
                current.Clear();
            }

            if (current.Length > 0) current.Append(' ');
            current.Append(sentence);
        }

        if (current.Length > 0) batches.Add(current.ToString());
        return batches;
    }

    private static IEnumerable<string> ByWords(string sentence, int max)
    {
        var current = new StringBuilder();
        foreach (var word in sentence.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (current.Length > 0 && current.Length + 1 + word.Length > max)
            {
                yield return current.ToString();
                current.Clear();
            }

            if (current.Length > 0) current.Append(' ');
            current.Append(word.Length > max ? word[..max] : word);
        }

        if (current.Length > 0) yield return current.ToString();
    }

    [GeneratedRegex(@"(?<=[.!?…])\s+|\n+")]
    private static partial Regex SentenceBreak();
}
