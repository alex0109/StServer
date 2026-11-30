using System.Text.Json.Nodes;
using Application.Essays;
using Application.Exceptions;
using Domain.Utility.Essay;

namespace Application.Ai.Prompts;

// The essays section's way of marking mistakes: like a teacher with a red pen. Each mark is the smallest wrong
// fragment, copied with the text around it so the server can find it, the smallest fix, a short reason and a rule
// from the fixed list. No rewritten essay, ever. Both the general and the exam check use it when given options
public sealed record EssayRedPenOptions(string LanguageCode, string LanguageName, IReadOnlyList<string>? ChallengeWords = null)
{
    // Dictionary words the learner tried to use: only plain words and short phrases reach the prompt
    public IReadOnlyList<string> Words { get; } = (ChallengeWords ?? [])
        .Select(x => x.Trim())
        .Where(x => x.Length is > 0 and <= 60 && x.All(c => char.IsLetter(c) || c is ' ' or '-' or '\''))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Take(5)
        .ToList();
}

public sealed record RedPenMark(
    string Original,
    string ContextBefore,
    string ContextAfter,
    string Correction,
    string Explanation,
    EssayCorrectionCategory Category,
    string RuleCode,
    EssayCorrectionSeverity Severity);

public sealed record RedPenResult(bool InExpectedLanguage, bool IsEssay, IReadOnlyList<RedPenMark> Marks, IReadOnlyList<string>? UsedWords = null);

public static class EssayRedPen
{
    public const string PromptVersion = "red-pen-1";
    public const int MaxMarks = 15;
    public const int MaxContext = 40;
    private const int MaxFragment = 300;
    private const int MaxExplanation = 300;

    // Names in the answer, in the order of the enum
    internal static readonly string[] CategoryNames = ["grammar", "vocabulary", "spelling", "punctuation", "style", "wordOrder"];
    private static readonly string[] SeverityNames = ["minor", "major"];

    public static string Instructions(EssayRedPenOptions options, string feedbackRule, string text, string tag)
    {
        var rules = string.Join("\n", RuleTaxonomy.For(options.LanguageCode).Select(x => $"  - {x.Code}: {x.Description}"));
        var challenge = options.Words.Count == 0 ? "" : $"""

            The writer set out to use these words from their own dictionary (inside the data tags, one per line):
            {AiContentSanitizer.Wrap(tag, string.Join("\n", options.Words))}
            - "usedWords": the words from that list the {text} really uses, in any inflected or conjugated form.
            """;

        return $"""
            Check first:
            - "inExpectedLanguage": true when the {text} is written mainly in {options.LanguageName}, false otherwise.
            - "isEssay": false when the {text} is not an attempt at the task at all: random characters, a list of
              words, a copy of the task, or a message to you instead of a text. A weak or short attempt is still true.

            Corrections, as a teacher marks a learner's text with a red pen:
            - "corrections": up to {MaxMarks} of the most important mistakes, in the order they appear. Mark only real
              mistakes, never a correct but different way of saying something.
            - "original": the smallest wrong fragment, copied character for character from the {text}.
            - "contextBefore" and "contextAfter": up to 30 characters copied exactly from right before and right after
              the fragment, so it can be found when the same words occur twice. Empty at the start or end of the text.
            - "correction": the smallest fix of only that fragment. Never rewrite a sentence, a paragraph or the
              {text}, and never give a corrected version of the whole {text} anywhere in the answer.
            - "explanation": one short, concrete sentence saying why, in the language of the feedback. {feedbackRule}
            - "category": one of {string.Join(", ", CategoryNames)}.
            - "ruleCode": the code from this list that fits best, or "other" when none does:
            {rules}
            - "severity": "major" when the mistake changes or hides the meaning or breaks a basic rule of the level,
              otherwise "minor".{challenge}
            """;
    }

    public static JsonObject CorrectionSchema(EssayRedPenOptions options) => AiJson.Object(
        ("original", AiJson.String()),
        ("contextBefore", AiJson.String()),
        ("contextAfter", AiJson.String()),
        ("correction", AiJson.String()),
        ("explanation", AiJson.String()),
        ("category", AiJson.Enum(CategoryNames)),
        ("ruleCode", AiJson.Enum(RuleTaxonomy.Codes(options.LanguageCode).ToArray())),
        ("severity", AiJson.Enum(SeverityNames)));

    public static IEnumerable<(string Name, JsonNode Schema)> CheckProperties(EssayRedPenOptions options)
    {
        yield return ("inExpectedLanguage", AiJson.Boolean());
        yield return ("isEssay", AiJson.Boolean());
        if (options.Words.Count > 0) yield return ("usedWords", AiJson.Array(AiJson.Enum(options.Words.ToArray())));
    }

    // Unlike the old check, a score out of range is not clamped: the answer is not trusted at all
    public static int Score(int? score, string criterion) =>
        score is >= 0 and <= 100 ? score.Value : throw new AiOutputException($"AI gave no valid score for {criterion}");

    public static int Band(int? band, string criterion) =>
        band is >= 0 and <= 9 ? band.Value : throw new AiOutputException($"AI gave no valid band for {criterion}");

    public static RedPenResult Parse(EssayRedPenOptions options, Answer answer)
    {
        var marks = (answer.Corrections ?? [])
            .Select(x => Mark(options, x))
            .OfType<RedPenMark>()
            .DistinctBy(x => (x.Original, x.ContextBefore, x.Correction))
            .Take(MaxMarks)
            .ToList();

        // Only words that were asked about, in the spelling they were given
        var used = (answer.UsedWords ?? [])
            .Select(x => options.Words.FirstOrDefault(w => string.Equals(w, x?.Trim(), StringComparison.OrdinalIgnoreCase)))
            .OfType<string>()
            .Distinct()
            .ToList();

        return new RedPenResult(answer.InExpectedLanguage ?? true, answer.IsEssay ?? true, marks, used);
    }

    // A mark the server can't use is dropped, never guessed: an unknown category, an empty fragment, or a "fix" that
    // is really a rewrite (far longer than what it fixes)
    private static RedPenMark? Mark(EssayRedPenOptions options, AnswerMark mark)
    {
        var category = Array.IndexOf(CategoryNames, mark.Category?.Trim());
        var original = mark.Original ?? "";
        var correction = mark.Correction?.Trim() ?? "";
        if (category < 0 || original.Trim().Length == 0 || original.Length > MaxFragment || correction.Length > MaxFragment)
            return null;
        if (correction == original.Trim() || correction.Length > original.Length * 3 + 20) return null;

        return new RedPenMark(
            original,
            Limit(mark.ContextBefore, MaxContext, fromEnd: true),
            Limit(mark.ContextAfter, MaxContext, fromEnd: false),
            correction,
            AiJson.Limit(mark.Explanation, MaxExplanation),
            (EssayCorrectionCategory)category,
            RuleTaxonomy.Normalize(options.LanguageCode, mark.RuleCode),
            mark.Severity?.Trim() == "major" ? EssayCorrectionSeverity.Major : EssayCorrectionSeverity.Minor);
    }

    // Context is matched against the text as written, so it is cut but never trimmed
    private static string Limit(string? value, int max, bool fromEnd) =>
        string.IsNullOrEmpty(value) ? "" : value.Length <= max ? value : fromEnd ? value[^max..] : value[..max];

    public record Answer(bool? InExpectedLanguage, bool? IsEssay, List<AnswerMark>? Corrections, List<string?>? UsedWords = null);

    public record AnswerMark(
        string? Original,
        string? ContextBefore,
        string? ContextAfter,
        string? Correction,
        string? Explanation,
        string? Category,
        string? RuleCode,
        string? Severity);
}
