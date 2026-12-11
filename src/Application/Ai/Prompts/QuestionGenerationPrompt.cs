using System.Text.Json.Nodes;
using Application.Videos;
using Domain.Utility.Ai;
using Domain.Utility.Question;

namespace Application.Ai.Prompts;

public record GeneratedOption(string Name, bool IsCorrect);

public record GeneratedQuestion(
    QuestionType Type,
    string Title,
    QuestionDifficulty Difficulty,
    string? Answer,
    IReadOnlyList<GeneratedOption> Options,
    bool IsTrue,
    string? Explanation,
    // Second of the video the answer is said at, for questions written from video subtitles
    int? VideoSeconds = null);

public class QuestionGenerationPrompt : IAiPrompt<IReadOnlyList<GeneratedQuestion>>
{
    public const int MaxContentLength = 24000;
    // Half an hour of subtitles with their times
    public const int MaxVideoContentLength = 48000;

    private readonly string _materialTitle;
    private readonly string _content;
    private readonly int _count;
    private readonly QuestionType? _type;
    private readonly IReadOnlyCollection<string> _existingTitles;
    private readonly bool _fromVideo;
    private readonly string _tag = AiContentSanitizer.NewContentTag();

    public QuestionGenerationPrompt(
        string materialTitle,
        string content,
        int count,
        QuestionType? type,
        IReadOnlyCollection<string> existingTitles,
        bool fromVideo = false)
    {
        _materialTitle = AiContentSanitizer.Clean(materialTitle, 200);
        _content = AiContentSanitizer.Clean(content, fromVideo ? MaxVideoContentLength : MaxContentLength);
        _count = count;
        _type = type;
        _existingTitles = existingTitles.Select(x => AiContentSanitizer.Clean(x, 200)).Take(50).ToList();
        _fromVideo = fromVideo;
    }

    public AiFeature Feature => AiFeature.QuestionGeneration;

    public AiRequest BuildRequest()
    {
        var types = _type switch
        {
            QuestionType.Open => "only \"open\" questions",
            QuestionType.Options => "only \"options\" questions",
            QuestionType.TrueFalse => "only \"trueFalse\" statements",
            _ => "a mix of \"open\", \"options\" and \"trueFalse\" questions",
        };

        var existing = _existingTitles.Count == 0
            ? "none"
            : string.Join("\n", _existingTitles.Select(x => "- " + x));

        // Subtitles carry their times, so every question can lead back to its moment in the video
        var videoRules = _fromVideo
            ? """
              - The material is the subtitles of a video: every line starts with [MM:SS], the moment it is said.
              - "videoAt": the [MM:SS] of the line the answer is in, without the brackets.

              """
            : "";

        var userPrompt = $"""
            Write {_count} study questions that check understanding of the material below. Use {types}.

            Requirements:
            - Every question must be answerable from the material alone and check an important idea, not trivia.
            - Write in the language of the material.
            - "title": the question, at most 100 characters. For "trueFalse" it is a statement.
            - "open": "answer" is a short model answer, at most 300 characters.
            - "options": 3 to 5 options of at most 100 characters, at least one correct, mark every option's "isCorrect".
            - "trueFalse": "isTrue" says whether the statement is true. Mix true and false statements.
            - "difficulty": easy, medium or hard.
            - "explanation": one sentence why the answer is right, at most 200 characters.
            - Fields that do not apply to a type: "" for text, [] for options, false for isTrue.
            {videoRules}
            Do not repeat these existing questions:
            {existing}

            The material is inside the data tags. Its title, also user data: "{_materialTitle}"
            {AiContentSanitizer.Wrap(_tag, _content)}
            """;

        return new AiRequest
        {
            Feature = Feature,
            SystemPrompt = AiPromptRules.System("a teacher who writes self-test questions", _tag),
            UserPrompt = userPrompt,
            OutputSchema = AiJson.ToElement(AiJson.Object(("questions", AiJson.Array(QuestionSchema(_fromVideo))))),
            MaxOutputTokens = 16000,
            Effort = AiEffort.Medium,
        };
    }

    public IReadOnlyList<GeneratedQuestion> Parse(string json)
    {
        var answer = AiJson.Read<Answer>(json);
        var result = new List<GeneratedQuestion>();

        foreach (var item in answer.Questions ?? [])
        {
            if (ReadQuestion(item, _fromVideo) is { } question) result.Add(question);
            if (result.Count == _count) break;
        }

        return result;
    }

    // One question as the model writes it; a generated material asks for its questions in the same shape
    public static JsonObject QuestionSchema(bool fromVideo = false)
    {
        var option = AiJson.Object(("text", AiJson.String()), ("isCorrect", AiJson.Boolean()));
        var fields = new List<(string, JsonNode)>
        {
            ("type", AiJson.Enum("open", "options", "trueFalse")),
            ("title", AiJson.String()),
            ("difficulty", AiJson.Enum("easy", "medium", "hard")),
            ("answer", AiJson.String()),
            ("options", AiJson.Array(option)),
            ("isTrue", AiJson.Boolean()),
            ("explanation", AiJson.String()),
        };
        if (fromVideo) fields.Add(("videoAt", AiJson.String()));

        return AiJson.Object(fields.ToArray());
    }

    // Null when the question breaks the rules of manual creation
    public static GeneratedQuestion? ReadQuestion(AnswerQuestion item, bool fromVideo = false)
    {
        var title = AiJson.Limit(item.Title, 100);
        if (title.Length == 0) return null;

        var difficulty = item.Difficulty switch
        {
            "easy" => QuestionDifficulty.Easy,
            "hard" => QuestionDifficulty.Hard,
            _ => QuestionDifficulty.Medium,
        };
        var explanation = AiJson.Limit(item.Explanation, 1000);
        var videoSeconds = fromVideo ? VideoTime.Parse(item.VideoAt) : null;

        switch (item.Type)
        {
            case "open":
                var modelAnswer = AiJson.Limit(item.Answer, 1000);
                return modelAnswer.Length == 0
                    ? null
                    : new GeneratedQuestion(QuestionType.Open, title, difficulty, modelAnswer, [], false, explanation, videoSeconds);

            case "options":
                var options = (item.Options ?? [])
                    .Select(x => new GeneratedOption(AiJson.Limit(x.Text, 500), x.IsCorrect))
                    .Where(x => x.Name.Length > 0)
                    .DistinctBy(x => x.Name.ToLowerInvariant())
                    .Take(6)
                    .ToList();
                // Same rules as manual creation: 2-6 options, at least one correct
                return options.Count < 2 || !options.Any(x => x.IsCorrect)
                    ? null
                    : new GeneratedQuestion(QuestionType.Options, title, difficulty, null, options, false, explanation, videoSeconds);

            case "trueFalse":
                return new GeneratedQuestion(QuestionType.TrueFalse, title, difficulty, null, [], item.IsTrue, explanation, videoSeconds);

            default:
                return null;
        }
    }

    private record Answer(List<AnswerQuestion>? Questions);

    public record AnswerQuestion(
        string? Type,
        string? Title,
        string? Difficulty,
        string? Answer,
        List<AnswerOption>? Options,
        bool IsTrue,
        string? Explanation,
        string? VideoAt = null);

    public record AnswerOption(string? Text, bool IsCorrect);
}
