using Application.Essays;
using Application.Exceptions;
using Domain.Utility.Ai;
using Domain.Utility.Essay;

namespace Application.Ai.Prompts;

public record EssayTopicDraft(string Title, string Task);

// One new writing task for a language, level and kind of text, or in the format of an exam. Every input is a code
// the server checked, never text a user typed, so there is no user content in this prompt
public class EssayTopicPrompt : IAiPrompt<EssayTopicDraft>
{
    public const int MaxTitle = 120;
    public const int MaxTask = 1500;

    // A theme picked by the server, so asking twice gives different topics
    private static readonly string[] Themes =
    [
        "home and housing", "work and career", "school and studying", "health and sport", "travel and holidays",
        "food and cooking", "family and friends", "technology and the internet", "environment and nature",
        "shopping and money", "culture, books and films", "city life and transport", "free time and hobbies",
        "neighbours and community", "public services and authorities", "media and news",
    ];

    private readonly string _language;
    private readonly string? _level;
    private readonly EssayTaskType _taskType;
    private readonly EssayFormat? _format;
    private readonly string _theme;
    private readonly string _tag = AiContentSanitizer.NewContentTag();

    // language is a plain name from EssayLanguages, never user text
    public EssayTopicPrompt(string language, string? level, EssayTaskType taskType, EssayFormat? format, int themeSeed)
    {
        _language = language;
        _level = level;
        _taskType = taskType;
        _format = format;
        _theme = Themes[Math.Abs(themeSeed % Themes.Length)];
    }

    public AiFeature Feature => AiFeature.EssayTopicGeneration;

    public AiRequest BuildRequest()
    {
        var kind = _taskType switch
        {
            EssayTaskType.FormalLetter => "a formal letter or e-mail (to an office, a company, a landlord, a teacher or an employer)",
            EssayTaskType.InformalLetter => "an informal letter or e-mail to a friend or a relative",
            EssayTaskType.Description => "a descriptive text about a person, a place, an experience or an everyday situation",
            EssayTaskType.Other => "a short text on a familiar topic",
            _ => "an opinion essay: a question or statement the writer takes a position on with reasons and examples",
        };

        var exam = _format is null
            ? $"The writer is at CEFR level {_level ?? "B1"}: the topic and the wording of the task must fit that level."
            : $"""
               Write it exactly in the format of the writing part of the {_format.ExamName}, level {_format.Level},
               for {(_format.Kind == EssayKind.Letter ? "a letter or e-mail" : "an essay or opinion text")}, the way that
               exam phrases its tasks: the situation, who to write to, and the points to cover
               {(_format.Facts.MinWords is { } min ? $", and \"at least {min} words\" or the word count the exam states" : "")}.
               """;

        var userPrompt = $"""
            Write one new writing task for a language learner.

            Language of the task: {_language}. Write the title and the task only in {_language}.
            Kind of text: {kind}.
            {exam}
            Theme: {_theme}. Choose a concrete, everyday situation within it that adults can write about from their own
            life. No politics that divide people, no religion, nothing sad or dangerous.

            "title": a short title for a list of topics, at most 80 characters.
            "task": the task as the learner reads it, at most 900 characters. For a letter, name the reader and give
            3-4 points to cover as a list with "–". Do not write an answer or an example text.
            """;

        var schema = AiJson.Object(("title", AiJson.String()), ("task", AiJson.String()));

        return new AiRequest
        {
            Feature = Feature,
            SystemPrompt = AiPromptRules.System("a teacher who writes writing tasks for language exams and courses", _tag),
            UserPrompt = userPrompt,
            OutputSchema = AiJson.ToElement(schema),
            MaxOutputTokens = 1500,
            Effort = AiEffort.Low,
        };
    }

    public EssayTopicDraft Parse(string json)
    {
        var answer = AiJson.Read<Answer>(json);
        var title = AiJson.Limit(answer.Title, MaxTitle);
        var task = AiJson.Limit(answer.Task, MaxTask);
        if (title.Length == 0 || task.Length == 0) throw new AiOutputException("AI gave no topic");
        return new EssayTopicDraft(title, task);
    }

    private record Answer(string? Title, string? Task);
}
