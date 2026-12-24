using Domain.Utility.Ai;
using Domain.Utility.SentenceDrill;
using Domain.Utility.WordExercise;

namespace Application.Ai.Prompts;

// The task a drill was issued for, as the check needs it. The word's article is folded into Word already
public sealed record SentenceDrillTask(
    SentenceTaskType Type,
    string LanguageCode,
    string LanguageName,
    string NativeLanguageName,
    // A1–C2 from the user's level, or null when it is unknown
    string? Level,
    string? Word = null,
    string? Translation = null,
    // The rule's plain description from the taxonomy (Rule task)
    string? RuleText = null,
    // The situation in English for the model (Situation task)
    string? SituationHint = null);

// Checks one short free-writing drill. It reuses the essays' red pen for the marks and the dictionary check's
// rules for the verdict, so a drilled sentence is judged exactly like a dictionary sentence and its mistakes get
// the same rule codes. Only the task line differs by kind; the marking engine is the shared one. Charges SentenceDrill
public sealed class SentenceDrillPrompt : IAiPrompt<WordCheckResult>
{
    private readonly SentenceDrillTask _task;
    private readonly string _text;
    private readonly string _tag = AiContentSanitizer.NewContentTag();
    private readonly EssayRedPenOptions _redPen;

    public SentenceDrillPrompt(SentenceDrillTask task, string text)
    {
        _task = task;
        _text = AiContentSanitizer.Clean(text, Domain.Entities.SentenceDrillAttempt.MaxAnswerLength);
        _redPen = new EssayRedPenOptions(task.LanguageCode, task.LanguageName);
    }

    public AiFeature Feature => AiFeature.SentenceDrill;

    private bool IsWord => _task.Type == SentenceTaskType.Word;

    public AiRequest BuildRequest()
    {
        var language = _task.LanguageName;
        var feedbackRule = $"Explanations are in {_task.NativeLanguageName}; \"original\", \"correction\" and the context stay in {language}.";

        var userPrompt = $"""
            A learner of {language} practises writing by hand. {TaskLine()}
            {Leniency()}

            Judge:
            {WordLines()}- "verdict": "correct" when the task is done and the writing has no real mistakes;
              "partly" when the task is done but there are mistakes; "incorrect" when the task is not done,
              the writing can't be understood, or it is empty.
            - "comment": one short, encouraging sentence in {_task.NativeLanguageName}, at most {WordCheckRules.MaxComment} characters.
            - "example": one natural model answer of your own in {language}, at most {WordCheckRules.MaxExample} characters; empty when the learner's is already natural.
            {EssayRedPen.Instructions(_redPen, feedbackRule, "text", _tag)}

            The learner's writing is inside the data tags:
            {AiContentSanitizer.Wrap(_tag, _text)}
            """;

        var properties = new List<(string Name, System.Text.Json.Nodes.JsonNode Schema)>(EssayRedPen.CheckProperties(_redPen));
        if (IsWord)
        {
            properties.Add(("wordUsed", AiJson.Boolean()));
            properties.Add(("rightMeaning", AiJson.Boolean()));
        }
        properties.Add(("verdict", AiJson.Enum(WordCheckRules.VerdictNames)));
        properties.Add(("comment", AiJson.String()));
        properties.Add(("example", AiJson.String()));
        properties.Add(("corrections", AiJson.Array(EssayRedPen.CorrectionSchema(_redPen))));

        return new AiRequest
        {
            Feature = Feature,
            SystemPrompt = AiPromptRules.System("a kind language teacher who checks short writing drills", _tag),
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
        // Writing that is not an attempt at the task at all is simply wrong
        var verdict = redPen.IsEssay
            ? WordCheckRules.Verdict(answer.Verdict, redPen.InExpectedLanguage)
            : redPen.InExpectedLanguage ? WordCheckVerdict.Incorrect : WordCheckVerdict.WrongLanguage;

        return new WordCheckResult(
            verdict,
            verdict == WordCheckVerdict.WrongLanguage ? [] : redPen.Marks,
            AiJson.Limit(answer.Comment, WordCheckRules.MaxComment),
            IsWord ? answer.WordUsed : null,
            IsWord ? answer.RightMeaning : null,
            WordCheckRules.Optional(answer.Example, WordCheckRules.MaxExample));
    }

    private string TaskLine() => _task.Type switch
    {
        SentenceTaskType.Word =>
            $"The task is to write one sentence using the word \"{_task.Word}\", meaning \"{_task.Translation}\". Any inflected or conjugated form counts.",
        SentenceTaskType.Rule =>
            $"The task is to write one or two sentences that correctly use this: {_task.RuleText}.",
        _ =>
            $"The task is to write two or three sentences about this everyday situation: {_task.SituationHint}.",
    };

    private string WordLines() => IsWord
        ? """
          - "wordUsed": true when the sentence uses the word in some form.
          - "rightMeaning": true when it is used in the meaning given above.

          """
        : "";

    // The learner's level makes the check kinder for beginners, never stricter for anyone
    private string Leniency() => _task.Level switch
    {
        "A1" or "A2" => $"The learner is a beginner ({_task.Level}): simple words and short sentences are fine; mark only mistakes that matter at this level.",
        "B1" or "B2" => $"The learner is at {_task.Level}: expect everyday grammar to be right, but don't ask for advanced style.",
        "C1" or "C2" => $"The learner is advanced ({_task.Level}): mark mistakes of grammar and word choice a careful writer would fix.",
        _ => "The learner's level is unknown: be lenient with style, strict only with real mistakes.",
    };

    private record Answer(string? Verdict, string? Comment, string? Example, bool? WordUsed, bool? RightMeaning);
}
