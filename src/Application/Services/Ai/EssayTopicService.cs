using Application.Ai.Prompts;
using Application.DTOs.Essay;
using Application.Essays;
using Application.Exceptions;
using Application.Interfaces;
using Domain.Utility.Essay;

namespace Application.Services.Ai;

// A new essay topic written by AI. It counts against the "essay topics" quota and is not stored: it becomes the
// task of the essay the user creates from it
public class EssayTopicService : IEssayTopicService
{
    private readonly IAiService _ai;

    public EssayTopicService(IAiService ai)
    {
        _ai = ai;
    }

    public async Task<EssayTopicDto> GenerateAsync(EssayTopicGenerateDto dto, CancellationToken cancellationToken = default)
    {
        EssayFormat? format = null;
        if (!string.IsNullOrWhiteSpace(dto.Format) && !EssayFormat.TryParse(dto.Format, out format))
            throw new BadRequestException("Unknown essay format");
        if (!Enum.IsDefined(dto.TaskType)) throw new BadRequestException("Unknown kind of essay");

        var language = format?.Language ?? dto.Language?.Trim();
        var languageName = EssayLanguages.Name(language) ?? throw new BadRequestException("Unknown essay language");

        var level = format?.Level ?? (string.IsNullOrWhiteSpace(dto.Level) ? null : dto.Level.Trim());
        if (level is not null && !EssayRules.IsLevel(level)) throw new BadRequestException("Unknown level");

        var taskType = format is null
            ? dto.TaskType
            : format.Kind == EssayKind.Essay ? EssayTaskType.Essay
            : dto.TaskType is EssayTaskType.FormalLetter or EssayTaskType.InformalLetter ? dto.TaskType : EssayTaskType.FormalLetter;

        var prompt = new EssayTopicPrompt(languageName, level, taskType, format, Random.Shared.Next());
        var result = await _ai.RunAsync(prompt, x => x.Task.Length > 0, "AI could not write a topic, please try again", cancellationToken);

        var target = EssayRules.TargetWords(level);
        return new EssayTopicDto
        {
            Title = result.Value.Title,
            Task = result.Value.Task,
            Language = language!,
            Level = level,
            TaskType = taskType,
            Format = format?.Code,
            MinWords = format?.Facts.MinWords ?? (format is null ? target?.Min : null),
            MaxWords = format is null ? target?.Max : null,
            TimeLimitMinutes = format?.Facts.Minutes,
        };
    }
}
