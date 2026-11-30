using Application.DTOs.Essay;
using Application.Essays;
using Application.Exceptions;
using Application.Interfaces;
using Application.Mappers;
using Domain.Entities;
using Domain.Utility.Admin;
using Domain.Utility.Essay;

namespace Application.Services;

// Library topics: the picker reads the active ones of a language, admins manage them
public class EssayPromptService : IEssayPromptService
{
    private readonly IEssayPromptRepository _prompts;
    private readonly IAdminAudit? _audit;
    private readonly TimeProvider _time;

    public EssayPromptService(IEssayPromptRepository prompts, TimeProvider time, IAdminAudit? audit = null)
    {
        _prompts = prompts;
        _time = time;
        _audit = audit;
    }

    public async Task<List<EssayPromptDto>> ListAsync(string language, string? level)
    {
        if (!EssayLanguages.IsKnown(language)) throw new BadRequestException("Unknown essay language");
        if (level is not null && !EssayRules.IsLevel(level)) throw new BadRequestException("Unknown level");

        return (await _prompts.ListActiveAsync(language, level)).Select(EssayMapper.ToDto).ToList();
    }

    public async Task<List<EssayPromptAdminDto>> ListForAdminAsync(string? language) =>
        (await _prompts.ListAllAsync(language)).Select(EssayMapper.ToAdminDto).ToList();

    public async Task<EssayPromptAdminDto> CreateAsync(EssayPromptSaveDto dto)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var prompt = new EssayPrompt
        {
            Id = Guid.NewGuid(),
            Title = "",
            Text = "",
            Language = "",
            CreatedAt = now,
        };
        Apply(prompt, dto, now);

        await _prompts.AddAsync(prompt);
        await _prompts.SaveChangesAsync();
        if (_audit is not null) await _audit.RecordAsync(AdminAction.CreateEssayPrompt, prompt.Id, $"{prompt.Language} {prompt.Level} {prompt.Format}".Trim());

        return EssayMapper.ToAdminDto(prompt);
    }

    public async Task<EssayPromptAdminDto?> UpdateAsync(Guid id, EssayPromptSaveDto dto)
    {
        var prompt = await _prompts.GetAsync(id);
        if (prompt is null) return null;

        Apply(prompt, dto, _time.GetUtcNow().UtcDateTime);
        await _prompts.SaveChangesAsync();
        if (_audit is not null) await _audit.RecordAsync(AdminAction.UpdateEssayPrompt, prompt.Id);

        return EssayMapper.ToAdminDto(prompt);
    }

    public async Task<bool> DeleteAsync(Guid id)
    {
        var prompt = await _prompts.GetAsync(id);
        if (prompt is null) return false;

        // A shipped topic would come back with the next start: it is switched off instead
        if (prompt.SeedKey is not null)
        {
            prompt.IsActive = false;
            prompt.UpdatedAt = _time.GetUtcNow().UtcDateTime;
        }
        else
        {
            _prompts.Remove(prompt);
        }

        await _prompts.SaveChangesAsync();
        if (_audit is not null) await _audit.RecordAsync(AdminAction.DeleteEssayPrompt, id);
        return true;
    }

    private static void Apply(EssayPrompt prompt, EssayPromptSaveDto dto, DateTime now)
    {
        var title = dto.Title?.Trim() ?? "";
        var text = EssayText.Normalize(dto.Text).Trim();
        if (title.Length == 0 || title.Length > EssayPrompt.MaxTitleLength)
            throw new BadRequestException($"A topic needs a title of at most {EssayPrompt.MaxTitleLength} characters");
        if (text.Length == 0 || text.Length > Essay.MaxTaskLength)
            throw new BadRequestException($"A topic needs a task of at most {Essay.MaxTaskLength} characters");
        if (!Enum.IsDefined(dto.TaskType)) throw new BadRequestException("Unknown kind of essay");

        EssayFormat? format = null;
        if (!string.IsNullOrWhiteSpace(dto.Format) && !EssayFormat.TryParse(dto.Format, out format))
            throw new BadRequestException("Unknown essay format");

        var language = format?.Language ?? dto.Language?.Trim();
        if (!EssayLanguages.IsKnown(language)) throw new BadRequestException("Unknown essay language");

        var level = format?.Level ?? (string.IsNullOrWhiteSpace(dto.Level) ? null : dto.Level.Trim());
        if (level is not null && !EssayRules.IsLevel(level)) throw new BadRequestException("Unknown level");

        if (dto.MinWords is < 0 or > 10_000 || dto.MaxWords is < 0 or > 10_000 || dto.TimeLimitMinutes is < 0 or > 600
            || dto.MinWords > dto.MaxWords)
            throw new BadRequestException("The word range or time limit is not valid");

        prompt.Title = title;
        prompt.Text = text;
        prompt.Language = language!;
        prompt.Level = level;
        prompt.TaskType = dto.TaskType;
        prompt.Format = format?.Code;
        prompt.MinWords = dto.MinWords is > 0 ? dto.MinWords : null;
        prompt.MaxWords = dto.MaxWords is > 0 ? dto.MaxWords : null;
        prompt.TimeLimitMinutes = dto.TimeLimitMinutes is > 0 ? dto.TimeLimitMinutes : null;
        prompt.IsActive = dto.IsActive;
        prompt.UpdatedAt = now;
    }
}
