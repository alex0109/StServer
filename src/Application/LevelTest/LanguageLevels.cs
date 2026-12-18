using Application.DTOs.LevelTest;
using Domain.Entities;

namespace Application.LevelTest;

// Plain words for a stored level, the same for every reader
public static class LanguageLevelText
{
    // "B1", "B1, closer to B2"; with the writing part: "B1, closer to B2; writing B1"
    public static string Describe(string level, string? closerTo, string? writingLevel = null)
    {
        var text = closerTo is null ? level : $"{level}, closer to {closerTo}";
        return writingLevel is null ? text : $"{text}; writing {writingLevel}";
    }

    public static LanguageLevelDto ToDto(LanguageLevel row) => new()
    {
        Language = row.Language,
        Level = row.Level,
        CloserTo = row.CloserTo,
        WritingLevel = row.WritingLevel,
        MeasuredAt = row.MeasuredAt,
        AttemptId = row.AttemptId,
        Summary = Describe(row.Level, row.CloserTo, row.WritingLevel),
    };
}
