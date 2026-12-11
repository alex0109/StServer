using System.Text;
using System.Text.Json.Nodes;
using Application.Ai.Text;
using Domain.Utility.Ai;
using Domain.Utility.Material;

namespace Application.Ai.Prompts;

// What the model wants to know before it writes; no options means a free answer
public record ClarifyingQuestion(string Text, IReadOnlyList<string> Options);

public record MaterialAnswer(string Question, string Answer);

// Language names from the user's settings, null when not set
public record MaterialGenerationContext(string AppLanguage, string? StudyLanguage, string? NativeLanguage);

public record GeneratedNote(string Title, IReadOnlyList<SummarySection> Sections, IReadOnlyList<GeneratedQuestion> Questions);

public record GeneratedMaterial(
    IReadOnlyList<ClarifyingQuestion> Clarify,
    string Title,
    MaterialType Type,
    // English name of the words' language, like "German"; null without words
    string? WordsLanguage,
    IReadOnlyList<GeneratedNote> Notes,
    IReadOnlyList<GeneratedEntry> Words)
{
    // The model asked instead of writing: nothing was made yet
    public bool AsksFirst => Clarify.Count > 0;

    public int QuestionCount => Notes.Sum(x => x.Questions.Count);
}

// A whole material from a request: notes in learning order, questions for each note and a dictionary. Before writing
// the model may ask up to three short questions once; the next request carries the answers and must write
public class MaterialGenerationPrompt : IAiPrompt<GeneratedMaterial>
{
    public const int MaxRequestLength = 1000;
    public const int MaxAnswerLength = 300;
    public const int MaxClarifyingQuestions = 3;
    public const int MaxNotes = 6;
    public const int MaxQuestions = 30;
    public const int MaxWords = 40;

    private const int MaxTitleLength = 70;
    private const int MaxNoteTitleLength = 120;

    // The kinds a generated material can be; the rest need a source the user has (a video, a book, a test)
    private static readonly MaterialType[] Types = [MaterialType.topic, MaterialType.course, MaterialType.practice, MaterialType.article];

    private readonly string _content;
    private readonly bool _mayAsk;
    private readonly MaterialGenerationContext _context;
    private readonly string _tag = AiContentSanitizer.NewContentTag();

    public MaterialGenerationPrompt(string request, IReadOnlyList<MaterialAnswer> answers, bool mayAsk, MaterialGenerationContext context)
    {
        var builder = new StringBuilder();
        builder.AppendLine("Request:").AppendLine(AiContentSanitizer.Clean(request, MaxRequestLength));

        if (answers.Count > 0)
        {
            builder.AppendLine().AppendLine("Answers to your questions:");
            foreach (var answer in answers.Take(MaxClarifyingQuestions))
            {
                builder.AppendLine($"- {AiContentSanitizer.Clean(answer.Question, MaxAnswerLength)}");
                builder.AppendLine($"  {AiContentSanitizer.Clean(answer.Answer, MaxAnswerLength)}");
            }
        }

        _content = builder.ToString();
        _mayAsk = mayAsk;
        _context = context;
    }

    public AiFeature Feature => AiFeature.MaterialGeneration;

    public AiRequest BuildRequest()
    {
        var firstStep = _mayAsk
            ? $"""
              First decide whether to ask before writing. Ask when something that changes the material a lot is missing:
              - for learning a language: the level (A1 to C2, or "beginner") when the request does not give it, the
                language itself when it is unclear, the goal when it changes the words (travel, work, an exam);
              - for a school or university subject: the level or the exam when the request does not say it;
              - for a request of a few words that could become very different materials: what it is for.
              Never ask about what the request already says or about what changes little. When you ask anyway, one
              more question may offer how many self-test questions to write in the whole material, at most {MaxQuestions}.
              To ask, put 1 to {MaxClarifyingQuestions} short questions in "clarify", each with 2 to 5 short answer "options"
              (at most 40 characters) to tap, or [] when only a free answer fits. Write the questions and every option in
              the language of the request. Then leave "title" "", "notes" [] and "words" [].
              Otherwise leave "clarify" [] and write the material.
              """
            : """
              The user has answered your questions or chose not to: write the material now, and choose sensibly whatever
              is still open.
              """;

        var userPrompt = $"""
            Build a study material from the user's request: short notes to learn from, self-test questions for every
            note and, when the topic has words worth memorising, a dictionary. The user starts learning from it right
            away, so it is complete, not a sample.

            About the user, from their settings:
            - App language: {_context.AppLanguage}
            - Language they learn: {_context.StudyLanguage ?? "not set"}
            - Native language: {_context.NativeLanguage ?? "not set"}

            {firstStep}

            How to write the material:
            - Speak to the user informally, as the app does ("ти" in Ukrainian, "du" in Norwegian).
            - Language: everything the user reads (titles, headings, explanations, questions, answers, explanations of
              answers) is in the language of the request, or in the one the request or the answers ask for. A material
              for learning a language is no exception: only the words, phrases and example sentences being learnt are in
              the language learnt, each with its meaning, so a beginner can follow. All of it is in the language learnt
              only when the user asks for that.
            - "title": a short title of the material, at most 60 characters.
            - "type": "topic" for a subject's topic or an exam question, "course" for a series of lessons,
              "practice" for exercises or language practice, "article" for one text to read.
            - "notes": 3 to 5 notes in learning order, 2 only for a narrow topic, at most {MaxNotes}. Each has a "title"
              of at most 60 characters and 2 to 5 "sections" with a short "heading", 1 to 3 "paragraphs" of at most 600
              characters and optional "bullets" of at most 200 characters for key facts, rules or examples.
            - "questions" of a note: 3 to 5 self-test questions answerable from that note alone, at most
              {MaxQuestions} in the whole material. Mix "open", "options" and "trueFalse" unless asked otherwise.
              "title" is the question, at most 100 characters, a statement for "trueFalse". "open": "answer" is a short
              model answer of at most 300 characters. "options": 3 to 5 options of at most 100 characters, at least one
              correct, every option's "isCorrect" set. "trueFalse": "isTrue" says whether the statement is true.
              "difficulty": easy, medium or hard. "explanation": one sentence why the answer is right, at most 200
              characters. Fields that do not apply to a type: "" for text, [] for options, false for isTrue.
            - "words": the key terms to memorise, up to {MaxWords}: 10 to 20 for a subject, 15 to 30 for a language,
              [] when there is nothing worth a dictionary. "term" in its dictionary form, at most 60 characters;
              "translation" its meaning in the user's native language (the app language when not set), at most 100
              characters; "transcription" IPA in square brackets when the term is in a foreign language, otherwise "";
              "partOfSpeech" one of the allowed values, "other" when none fits; "article": {AiPartsOfSpeech.ArticleRule}
              "example" a short sentence with the term, "exampleTranslation" that sentence translated, both at most
              150 characters, "" when not useful.
            - "wordsLanguage": the language of the terms as an English name, like "German"; "" without words.
            - Follow the numbers the user gave for notes, questions or words, within these limits.
            - Before answering, check the whole material: every note has its questions, and a material for learning a
              language has its words. One note without questions is not a material: write all of it.

            The request is inside the data tags:
            {AiContentSanitizer.Wrap(_tag, _content)}
            """;

        var section = AiJson.Object(
            ("heading", AiJson.String()),
            ("paragraphs", AiJson.Array(AiJson.String())),
            ("bullets", AiJson.Array(AiJson.String())));
        var note = AiJson.Object(
            ("title", AiJson.String()),
            ("sections", AiJson.Array(section)),
            ("questions", AiJson.Array(QuestionGenerationPrompt.QuestionSchema())));

        var fields = new List<(string, JsonNode)>();
        if (_mayAsk)
        {
            fields.Add(("clarify", AiJson.Array(AiJson.Object(
                ("question", AiJson.String()),
                ("options", AiJson.Array(AiJson.String()))))));
        }
        fields.Add(("title", AiJson.String()));
        fields.Add(("type", AiJson.Enum(Types.Select(x => x.ToString()).ToArray())));
        fields.Add(("notes", AiJson.Array(note)));
        fields.Add(("wordsLanguage", AiJson.String()));
        fields.Add(("words", AiJson.Array(DictionaryGenerationPrompt.EntrySchema())));

        return new AiRequest
        {
            Feature = Feature,
            SystemPrompt = AiPromptRules.Author("a teacher who writes study materials", _tag),
            UserPrompt = userPrompt,
            OutputSchema = AiJson.ToElement(AiJson.Object(fields.ToArray())),
            // A full material of 6 notes, 30 questions and 40 words with the model's thinking comes close to 16k
            MaxOutputTokens = 24000,
            Effort = AiEffort.Medium,
        };
    }

    public GeneratedMaterial Parse(string json)
    {
        var answer = AiJson.Read<Answer>(json);

        var clarify = _mayAsk
            ? (answer.Clarify ?? [])
                .Select(x => new ClarifyingQuestion(
                    AiJson.Limit(x.Question, 200),
                    (x.Options ?? []).Select(o => AiJson.Limit(o, 60)).Where(o => o.Length > 0)
                        .Distinct(StringComparer.OrdinalIgnoreCase).Take(5).ToList()))
                .Where(x => x.Text.Length > 0)
                .Take(MaxClarifyingQuestions)
                .ToList()
            : [];

        // Asking wins over anything written next to it: the answers decide what the material becomes
        if (clarify.Count > 0)
            return new GeneratedMaterial(clarify, "", MaterialType.topic, null, [], []);

        var questionTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var notes = new List<GeneratedNote>();
        foreach (var item in (answer.Notes ?? []).Take(MaxNotes))
        {
            var sections = (item.Sections ?? [])
                .Take(8)
                .Select(x => new SummarySection(
                    AiJson.Limit(x.Heading, 200),
                    (x.Paragraphs ?? []).Select(p => AiJson.Limit(p, 2000)).Where(p => p.Length > 0).Take(6).ToList(),
                    (x.Bullets ?? []).Select(b => AiJson.Limit(b, 500)).Where(b => b.Length > 0).Take(20).ToList()))
                .Where(x => x.Paragraphs.Count > 0 || x.Bullets.Count > 0)
                .ToList();
            if (sections.Count == 0) continue;

            var questions = new List<GeneratedQuestion>();
            foreach (var raw in item.Questions ?? [])
            {
                if (questionTitles.Count >= MaxQuestions) break;
                if (QuestionGenerationPrompt.ReadQuestion(raw) is { } question && questionTitles.Add(question.Title))
                    questions.Add(question);
            }

            var title = AiJson.Limit(item.Title, MaxNoteTitleLength);
            notes.Add(new GeneratedNote(title.Length > 0 ? title : sections[0].Heading, sections, questions));
        }

        var terms = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var words = (answer.Words ?? [])
            .Select(DictionaryGenerationPrompt.ReadEntry)
            .OfType<GeneratedEntry>()
            .Where(x => terms.Add(x.Term))
            .Take(MaxWords)
            .ToList();

        var materialTitle = AiJson.Limit(answer.Title, MaxTitleLength);
        if (materialTitle.Length == 0 && notes.Count > 0) materialTitle = AiJson.Limit(notes[0].Title, MaxTitleLength);

        var type = Enum.TryParse<MaterialType>(answer.Type, out var parsed) && Types.Contains(parsed) ? parsed : MaterialType.topic;
        var wordsLanguage = AiJson.Limit(answer.WordsLanguage, 40);

        return new GeneratedMaterial([], materialTitle, type, words.Count > 0 && wordsLanguage.Length > 0 ? wordsLanguage : null, notes, words);
    }

    private record Answer(
        List<AnswerClarify>? Clarify,
        string? Title,
        string? Type,
        List<AnswerNote>? Notes,
        string? WordsLanguage,
        List<DictionaryGenerationPrompt.AnswerEntry>? Words);

    private record AnswerClarify(string? Question, List<string>? Options);

    private record AnswerNote(string? Title, List<AnswerSection>? Sections, List<QuestionGenerationPrompt.AnswerQuestion>? Questions);

    private record AnswerSection(string? Heading, List<string>? Paragraphs, List<string>? Bullets);
}
