using Application.DTOs.Library;
using Application.LevelTest;

namespace Application.DTOs.LevelTest;

// A language the test can be taken in
public class LevelTestLanguageDto
{
    public required string Language { get; init; }
    public int Questions { get; init; }
}

public class LevelTestStartDto
{
    public string? Language { get; init; }
}

// A question as it is shown: options already in this attempt's order, nothing says which is right
public class LevelTestQuestionDto
{
    public required string Id { get; init; }
    public LevelTestSkill Skill { get; init; }
    public string? Text { get; init; }
    public required string Stem { get; init; }
    public required List<string> Options { get; init; }
}

// Choice is the position of the option as it was shown
public class LevelTestAnswerDto
{
    // The choice for "I don't know"
    public const int DontKnow = -1;

    public string? ItemId { get; init; }
    public int Choice { get; init; }
}

public class LevelTestStateDto
{
    public Guid AttemptId { get; init; }
    public required string Language { get; init; }
    // Only in the answer that starts a guest's attempt: it is needed for every later request and is not kept
    public string? Token { get; init; }
    public bool Finished { get; init; }
    // The attempt belongs to an account (the caller's), not to a guest token
    public bool Claimed { get; init; }
    public LevelTestQuestionDto? Question { get; init; }
    public int Answered { get; init; }
    public int MinQuestions { get; init; }
    public int MaxQuestions { get; init; }
    public LevelTestResultDto? Result { get; init; }
}

public class LevelTestTopicDto
{
    public required string Key { get; init; }
    // Names by interface language code: uk, en-GB, nb
    public required IReadOnlyDictionary<string, string> Names { get; init; }
}

public class LevelTestSkillDto
{
    public LevelTestSkill Skill { get; init; }
    public int Answered { get; init; }
    public int Correct { get; init; }
    public required string Level { get; init; }
    public LevelTestSkillRelation Relation { get; init; }
}

public class LevelTestWritingTaskDto
{
    public required string Level { get; init; }
    public required string Task { get; init; }
    public int MinWords { get; init; }
    public int MaxWords { get; init; }
}

public class LevelWritingSubmitDto
{
    public string? Text { get; init; }
}

public class LevelWritingResultDto
{
    public required string Level { get; init; }
    public string? CloserTo { get; init; }
    public required string Comment { get; init; }
    public List<string> Strengths { get; init; } = [];
    public List<string> Improvements { get; init; } = [];
    // The language code the feedback is written in
    public required string FeedbackLanguage { get; init; }
    public DateTime CheckedAt { get; init; }
}

public class LevelTestResultDto
{
    public required string Level { get; init; }
    public string? CloserTo { get; init; }
    public int Answered { get; init; }
    public int Correct { get; init; }
    public DateTime FinishedAt { get; init; }
    public List<LevelTestSkillDto> Skills { get; init; } = [];
    // Topics with mistakes at or below the level, and topics answered right above it
    public List<LevelTestTopicDto> WeakTopics { get; init; } = [];
    public List<LevelTestTopicDto> StrongTopics { get; init; } = [];
    // Library materials in this language near this level
    public List<LibraryItemSummaryDto> Materials { get; init; } = [];
    public LevelTestWritingTaskDto? WritingTask { get; init; }
    public LevelWritingResultDto? Writing { get; init; }
}

// A user's level in one language, as features that adapt to the learner read it
public class LanguageLevelDto
{
    public required string Language { get; init; }
    public required string Level { get; init; }
    public string? CloserTo { get; init; }
    public string? WritingLevel { get; init; }
    public DateTime MeasuredAt { get; init; }
    public Guid? AttemptId { get; init; }
    // Ready for a prompt or a label: "B1, closer to B2"
    public required string Summary { get; init; }
}
