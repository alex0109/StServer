using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Application.Languages;
using Domain.Utility.Flashcard;
using FuzzySharp;

namespace Application.Evaluators;

public enum TypingReason
{
    Exact,
    // Another accepted form: an alternative of the entry, or ß for ss in German
    Equivalent,
    // Only the capitals differ; with a hint where the language has a rule (German nouns)
    Casing,
    Diacritics,
    WrongArticle,
    MissingArticle,
    Typo,
    Different,
    Empty,
}

public sealed record TypingResult(
    ExerciseVerdict Verdict,
    TypingReason Reason,
    // The right answer as shown, and the places in it where the answer differed
    string Expected,
    IReadOnlyList<int> Highlight,
    // The language's rule to remember, e.g. "nouns_capitalized"
    string? Hint);

public class WordTypingOptions
{
    public const string SectionName = "WordTyping";

    // From this FuzzySharp ratio a different spelling counts as a typo of the right word
    public int FuzzyMinScore { get; set; } = 85;

    // Short words get no typo tolerance: "Hund" and "Hand" are different words
    public int NoFuzzyUpToLength { get; set; } = 3;
}

// Checks a typed word against the right one, in a fixed order: exact, accepted equivalents, capitals,
// accents, the article, a small typo, otherwise wrong. Everything is compared after NFC and single spaces
public static partial class WordTypingEvaluator
{
    public static TypingResult Evaluate(
        string expected, string? answer, IReadOnlyCollection<string> alternatives, LanguageRule? rule, WordTypingOptions options)
    {
        var right = Normalize(expected);
        var typed = Normalize(answer);
        if (typed.Length == 0) return new(ExerciseVerdict.Wrong, TypingReason.Empty, right, [], null);

        var candidates = new[] { right }.Concat(alternatives.Select(Normalize)).Where(x => x.Length > 0).Distinct().ToList();

        // 1. The very same
        foreach (var candidate in candidates)
            if (typed == candidate)
                return new(ExerciseVerdict.Correct, candidate == right ? TypingReason.Exact : TypingReason.Equivalent, candidate, [], null);

        // 2. A form the language counts as the same (ß for ss), and 3. only the capitals differ
        foreach (var candidate in candidates)
        {
            var typedForm = rule is null ? typed : ApplyEquivalents(typed, rule);
            var rightForm = rule is null ? candidate : ApplyEquivalents(candidate, rule);

            if (typedForm == rightForm)
                return new(ExerciseVerdict.Correct, TypingReason.Equivalent, candidate, [], null);

            if (!string.Equals(typedForm, rightForm, StringComparison.InvariantCultureIgnoreCase)) continue;

            var hint = rule is { CapitalizedNouns: true } && HasCapitalLost(typed, candidate) ? "nouns_capitalized" : null;
            return new(ExerciseVerdict.Correct, TypingReason.Casing, candidate, Differences(typed, candidate), hint);
        }

        // 4. Only accents and special letters (ø/o, ü/u, ß/ss...)
        foreach (var candidate in candidates)
            if (Fold(typed) == Fold(candidate))
                return new(ExerciseVerdict.Almost, TypingReason.Diacritics, candidate, Differences(typed, candidate), null);

        // 5. The word is right, the article isn't
        if (rule is { Articles.Count: > 0 } && SplitArticle(right, rule) is { } expectedParts)
        {
            var typedParts = SplitArticle(typed, rule);
            var typedWord = typedParts?.Word ?? typed;
            if (Fold(typedWord) == Fold(expectedParts.Word))
            {
                return typedParts is null
                    ? new(ExerciseVerdict.Almost, TypingReason.MissingArticle, right, Enumerable.Range(0, expectedParts.Article.Length).ToList(), null)
                    : new(ExerciseVerdict.Almost, TypingReason.WrongArticle, right, Enumerable.Range(0, expectedParts.Article.Length).ToList(), null);
            }
        }

        // 6. A small typo, only in words long enough to tell one from another word
        foreach (var candidate in candidates)
        {
            if (candidate.Length <= options.NoFuzzyUpToLength) continue;
            if (Fuzz.Ratio(Fold(typed), Fold(candidate)) >= options.FuzzyMinScore)
                return new(ExerciseVerdict.Almost, TypingReason.Typo, candidate, Differences(typed, candidate), null);
        }

        // 7. Wrong
        return new(ExerciseVerdict.Wrong, TypingReason.Different, right, [], null);
    }

    public static string Normalize(string? value) =>
        value is null ? "" : Spaces().Replace(value.Normalize(NormalizationForm.FormC).Trim(), " ");

    // Lower case without accents, with the special letters written out: the letters of the word, not their marks
    public static string Fold(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var c in value.ToLowerInvariant())
        {
            switch (c)
            {
                case 'ß': builder.Append("ss"); break;
                case 'æ': builder.Append("ae"); break;
                case 'œ': builder.Append("oe"); break;
                case 'ø': builder.Append('o'); break;
                case 'ł': builder.Append('l'); break;
                default:
                    foreach (var part in c.ToString().Normalize(NormalizationForm.FormD))
                        if (CharUnicodeInfo.GetUnicodeCategory(part) != UnicodeCategory.NonSpacingMark)
                            builder.Append(part);
                    break;
            }
        }
        return builder.ToString();
    }

    private static string ApplyEquivalents(string value, LanguageRule rule)
    {
        var result = value;
        foreach (var (a, b) in rule.Equivalents) result = result.Replace(a, b, StringComparison.Ordinal);
        return result;
    }

    // "hund" for "Hund": a capital the language asks for was left out
    private static bool HasCapitalLost(string typed, string expected)
    {
        for (var i = 0; i < Math.Min(typed.Length, expected.Length); i++)
            if (char.IsUpper(expected[i]) && char.IsLower(typed[i])) return true;
        return false;
    }

    private sealed record ArticleParts(string Article, string Word);

    private static ArticleParts? SplitArticle(string value, LanguageRule rule)
    {
        var space = value.IndexOf(' ');
        if (space <= 0) return null;
        var first = value[..space];
        return rule.Articles.Contains(first) ? new ArticleParts(first, value[(space + 1)..]) : null;
    }

    // Places in the right answer that the typed one got wrong, from the cheapest edit between the two
    public static IReadOnlyList<int> Differences(string typed, string expected)
    {
        var a = typed;
        var b = expected;
        var cost = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) cost[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) cost[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
        for (var j = 1; j <= b.Length; j++)
            cost[i, j] = Math.Min(Math.Min(cost[i - 1, j] + 1, cost[i, j - 1] + 1), cost[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));

        var places = new List<int>();
        int x = a.Length, y = b.Length;
        while (x > 0 || y > 0)
        {
            if (x > 0 && y > 0 && cost[x, y] == cost[x - 1, y - 1] + (a[x - 1] == b[y - 1] ? 0 : 1))
            {
                if (a[x - 1] != b[y - 1]) places.Add(y - 1);
                x--;
                y--;
            }
            else if (y > 0 && cost[x, y] == cost[x, y - 1] + 1)
            {
                // A letter of the right answer that is missing
                places.Add(y - 1);
                y--;
            }
            else
            {
                // An extra letter typed: nothing to mark in the right answer
                x--;
            }
        }

        places.Reverse();
        return places;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}
