using Domain.Utility.Ai;
using Domain.Utility.WordExercise;

namespace Application.Ai.Prompts;

// The word being practised, as the learner's dictionary has it
public sealed record WordCheckWord(
    string Term,
    string? Article,
    string Translation,
    // A language code of the word, or null when the dictionary and the profile don't say
    string? LanguageCode,
    string? LanguageName,
    string NativeLanguageName,
    // A1–C2 from onboarding or the library material
    string? Level);

// What AI said about one sentence or definition; corrections are the essays section's red-pen marks
public sealed record WordCheckResult(
    WordCheckVerdict Verdict,
    IReadOnlyList<RedPenMark> Corrections,
    string Comment,
    bool? WordUsed = null,
    bool? RightMeaning = null,
    string? Example = null,
    string? Missing = null,
    string? ModelDefinition = null);

internal static class WordCheckRules
{
    public const int MaxComment = 160;
    public const int MaxExample = 200;
    public const int MaxDefinition = 200;
    internal static readonly string[] VerdictNames = ["correct", "partly", "incorrect"];

    public static string Word(WordCheckWord word) =>
        word.Article is { Length: > 0 } article && !word.Term.StartsWith($"{article} ", StringComparison.OrdinalIgnoreCase)
            ? $"{article} {word.Term}"
            : word.Term;

    public static string Language(WordCheckWord word) => word.LanguageName ?? "the language of the word";

    // The learner's level makes the check kinder for beginners, never stricter for anyone
    public static string Leniency(WordCheckWord word) => word.Level switch
    {
        "A1" or "A2" => $"The learner is a beginner ({word.Level}): simple words and short sentences are fine; mark only mistakes that matter at this level.",
        "B1" or "B2" => $"The learner is at {word.Level}: expect everyday grammar to be right, but don't ask for advanced style.",
        "C1" or "C2" => $"The learner is advanced ({word.Level}): mark mistakes of grammar and word choice a careful writer would fix.",
        _ => "The learner's level is unknown: be lenient with style, strict only with real mistakes.",
    };

    public static WordCheckVerdict Verdict(string? value, bool inExpectedLanguage)
    {
        if (!inExpectedLanguage) return WordCheckVerdict.WrongLanguage;
        return Array.IndexOf(VerdictNames, value?.Trim().ToLowerInvariant()) switch
        {
            0 => WordCheckVerdict.Correct,
            1 => WordCheckVerdict.Partly,
            2 => WordCheckVerdict.Incorrect,
            _ => throw new Exceptions.AiOutputException("AI gave no valid verdict"),
        };
    }

    public static string? Optional(string? value, int max)
    {
        var limited = AiJson.Limit(value, max);
        return limited.Length == 0 ? null : limited;
    }
}

// "Write a sentence with the word": was the word used, in its meaning, and what to fix, as a red pen would mark it
public sealed class WordSentenceCheckPrompt : IAiPrompt<WordCheckResult>
{
    private readonly WordCheckWord _word;
    private readonly string _sentence;
    private readonly string _tag = AiContentSanitizer.NewContentTag();
    private readonly EssayRedPenOptions _redPen;

    public WordSentenceCheckPrompt(WordCheckWord word, string sentence)
    {
        _word = word;
        _sentence = AiContentSanitizer.Clean(sentence, Domain.Entities.WordExerciseAttempt.MaxAnswerLength);
        _redPen = new EssayRedPenOptions(word.LanguageCode ?? "", WordCheckRules.Language(word));
    }

    public AiFeature Feature => AiFeature.WordCheck;

    public AiRequest BuildRequest()
    {
        var language = WordCheckRules.Language(_word);
        var userPrompt = $"""
            A learner of {language} practises one word by writing a sentence with it.
            The word is "{WordCheckRules.Word(_word)}", meaning "{_word.Translation}". Any inflected or conjugated form counts.
            {WordCheckRules.Leniency(_word)}

            Judge:
            - "wordUsed": true when the sentence uses the word in some form.
            - "rightMeaning": true when it is used in the meaning given above.
            - "verdict": "correct" when the word is used rightly and the sentence has no real mistakes;
              "partly" when the word is used rightly but the sentence has mistakes;
              "incorrect" when the word is missing, used in another meaning, or the sentence can't be understood.
            - "comment": one short, encouraging sentence in {_word.NativeLanguageName}, at most {WordCheckRules.MaxComment} characters.
            - "example": one natural sentence of your own with the word, in {language}; empty when the learner's is already natural.
            {EssayRedPen.Instructions(_redPen, $"Explanations are in {_word.NativeLanguageName}; \"original\", \"correction\" and the context stay in {language}.", "sentence", _tag)}

            The learner's sentence is inside the data tags:
            {AiContentSanitizer.Wrap(_tag, _sentence)}
            """;

        var properties = new List<(string Name, System.Text.Json.Nodes.JsonNode Schema)>(EssayRedPen.CheckProperties(_redPen))
        {
            ("wordUsed", AiJson.Boolean()),
            ("rightMeaning", AiJson.Boolean()),
            ("verdict", AiJson.Enum(WordCheckRules.VerdictNames)),
            ("comment", AiJson.String()),
            ("example", AiJson.String()),
            ("corrections", AiJson.Array(EssayRedPen.CorrectionSchema(_redPen))),
        };

        return new AiRequest
        {
            Feature = Feature,
            SystemPrompt = AiPromptRules.System("a kind language teacher who checks short sentences", _tag),
            UserPrompt = userPrompt,
            OutputSchema = AiJson.ToElement(AiJson.Object(properties.ToArray())),
            MaxOutputTokens = 4000,
            Effort = AiEffort.Low,
        };
    }

    public WordCheckResult Parse(string json)
    {
        var answer = AiJson.Read<Answer>(json);
        var redPen = EssayRedPen.Parse(_redPen, AiJson.Read<EssayRedPen.Answer>(json));
        // Not an attempt at a sentence at all is simply wrong
        var verdict = redPen.IsEssay
            ? WordCheckRules.Verdict(answer.Verdict, redPen.InExpectedLanguage)
            : redPen.InExpectedLanguage ? WordCheckVerdict.Incorrect : WordCheckVerdict.WrongLanguage;

        return new WordCheckResult(
            verdict,
            verdict == WordCheckVerdict.WrongLanguage ? [] : redPen.Marks,
            AiJson.Limit(answer.Comment, WordCheckRules.MaxComment),
            answer.WordUsed,
            answer.RightMeaning,
            WordCheckRules.Optional(answer.Example, WordCheckRules.MaxExample));
    }

    private record Answer(string? Verdict, string? Comment, string? Example, bool? WordUsed, bool? RightMeaning);
}

// "Explain the word": the meaning first. In the word's language a few light grammar notes too; in the learner's own
// language only the meaning counts. A model definition always comes back
public sealed class WordDefinitionCheckPrompt : IAiPrompt<WordCheckResult>
{
    private readonly WordCheckWord _word;
    private readonly string _definition;
    private readonly AnswerLanguage _mode;
    private readonly string _tag = AiContentSanitizer.NewContentTag();
    private readonly EssayRedPenOptions _redPen;

    public WordDefinitionCheckPrompt(WordCheckWord word, AnswerLanguage mode, string definition)
    {
        _word = word;
        _mode = mode;
        _definition = AiContentSanitizer.Clean(definition, Domain.Entities.WordExerciseAttempt.MaxAnswerLength);
        _redPen = mode == AnswerLanguage.Target
            ? new EssayRedPenOptions(word.LanguageCode ?? "", WordCheckRules.Language(word))
            : new EssayRedPenOptions("", word.NativeLanguageName);
    }

    public AiFeature Feature => AiFeature.WordCheck;

    private string AnswerLanguageName => _mode == AnswerLanguage.Target ? WordCheckRules.Language(_word) : _word.NativeLanguageName;

    public AiRequest BuildRequest()
    {
        var language = WordCheckRules.Language(_word);
        var notes = _mode == AnswerLanguage.Target
            ? EssayRedPen.Instructions(_redPen,
                $"Explanations are in {_word.NativeLanguageName}; \"original\", \"correction\" and the context stay in {language}. " +
                "Keep to at most 3 light grammar notes: the meaning matters most.", "definition", _tag)
            : $"""
              - "inExpectedLanguage": true when the definition is written mainly in {AnswerLanguageName}, false otherwise.
              - "isEssay": false when it is not an attempt at a definition at all: random characters, a copy of the word, or a message to you.
              - "corrections": always empty: in the learner's own language only the meaning is judged.
              """;

        var userPrompt = $"""
            A learner of {language} explains in their own words, in {AnswerLanguageName}, what the word "{WordCheckRules.Word(_word)}" means.
            One right meaning is "{_word.Translation}"; another real meaning of the word counts as right too.
            {WordCheckRules.Leniency(_word)}

            Judge the meaning first; style and small slips do not change it.
            - "verdict": "correct" when the explanation gives the word's meaning; "partly" when it is close but too broad,
              too narrow or misses the key part; "incorrect" when it is another meaning, unrelated or empty.
            - "missing": what the explanation lacks, in {_word.NativeLanguageName}, at most {WordCheckRules.MaxComment} characters; empty when correct.
            - "modelDefinition": a short, clear definition of the word in {AnswerLanguageName}, at most {WordCheckRules.MaxDefinition} characters.
            - "comment": one short, encouraging sentence in {_word.NativeLanguageName}, at most {WordCheckRules.MaxComment} characters.
            {notes}

            The learner's definition is inside the data tags:
            {AiContentSanitizer.Wrap(_tag, _definition)}
            """;

        var properties = new List<(string Name, System.Text.Json.Nodes.JsonNode Schema)>(EssayRedPen.CheckProperties(_redPen))
        {
            ("verdict", AiJson.Enum(WordCheckRules.VerdictNames)),
            ("missing", AiJson.String()),
            ("modelDefinition", AiJson.String()),
            ("comment", AiJson.String()),
            ("corrections", AiJson.Array(EssayRedPen.CorrectionSchema(_redPen))),
        };

        return new AiRequest
        {
            Feature = Feature,
            SystemPrompt = AiPromptRules.System("a fair language teacher who checks word meanings", _tag),
            UserPrompt = userPrompt,
            OutputSchema = AiJson.ToElement(AiJson.Object(properties.ToArray())),
            MaxOutputTokens = 4000,
            Effort = AiEffort.Low,
        };
    }

    public WordCheckResult Parse(string json)
    {
        var answer = AiJson.Read<Answer>(json);
        var redPen = EssayRedPen.Parse(_redPen, AiJson.Read<EssayRedPen.Answer>(json));
        var verdict = redPen.IsEssay
            ? WordCheckRules.Verdict(answer.Verdict, redPen.InExpectedLanguage)
            : redPen.InExpectedLanguage ? WordCheckVerdict.Incorrect : WordCheckVerdict.WrongLanguage;

        return new WordCheckResult(
            verdict,
            // Notes only where grammar counts: a definition in the word's language
            _mode == AnswerLanguage.Target && verdict != WordCheckVerdict.WrongLanguage ? redPen.Marks.Take(3).ToList() : [],
            AiJson.Limit(answer.Comment, WordCheckRules.MaxComment),
            Missing: verdict == WordCheckVerdict.Correct ? null : WordCheckRules.Optional(answer.Missing, WordCheckRules.MaxComment),
            ModelDefinition: WordCheckRules.Optional(answer.ModelDefinition, WordCheckRules.MaxDefinition));
    }

    private record Answer(string? Verdict, string? Comment, string? Missing, string? ModelDefinition);
}
