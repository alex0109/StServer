using Application.Schedulers;
using Application.DTOs.Option;
using Domain.Entities;
using Application.DTOs.Question;
using Domain.Utility.Question;

namespace Application.Mappers;

public static class QuestionMapper
{
    public static Question ToEntityOpenQuestion(OpenQuestionCreateDto dto, Guid materialId, Guid userId)
    {
        return new Question
        {
            Id = Guid.NewGuid(),
            MaterialId = materialId,
            NoteId = dto.NoteId,
            UserId = userId,
            Title = dto.Title,
            Answer = dto.Answer,
            QuestionDifficulty =  dto.QuestionDifficulty,
            QuestionType = QuestionType.Open,
            Explanation = dto?.Explanation,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
    }
    
    public static Question ToEntityOptionsQuestion(OptionQuestionCreateDto dto, Guid materialId, Guid userId)
    {
        return new Question
        {
            Id = Guid.NewGuid(),
            MaterialId = materialId,
            NoteId = dto.NoteId,
            UserId = userId,
            Title = dto.Title,
            QuestionType = QuestionType.Options,
            QuestionDifficulty =  dto.QuestionDifficulty,
            Explanation = dto?.Explanation,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
    }

    public static Question ToEntityTrueFalseQuestion(TrueFalseQuestionCreateDto dto, Guid materialId, Guid userId)
    {
        return new Question
        {
            Id = Guid.NewGuid(),
            MaterialId = materialId,
            NoteId = dto.NoteId,
            UserId = userId,
            Title = dto.Title,
            QuestionType = QuestionType.TrueFalse,
            QuestionDifficulty =  dto.QuestionDifficulty,
            Explanation = dto.Explanation,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };
    }

    public static QuestionResponseDto ToDto(Question entity) =>
        ToDto(entity, FlashcardSchedulerOptions.DefaultLeechLapses);

    public static QuestionResponseDto ToDto(Question entity, int leechLapses)
    {
        return new QuestionResponseDto
        {
            Id = entity.Id,
            MaterialId = entity.MaterialId,
            NoteId = entity.NoteId,
            Title = entity.Title,
            Answer = entity.Answer,
            QuestionType = entity.QuestionType,
            Explanation = entity.Explanation,
            VideoSeconds = entity.VideoSeconds,
            QuestionDifficulty = entity.QuestionDifficulty,
            Options = entity.Options.OrderBy(o => o.Position).Select(o => new OptionResponseDto
            {
                Id = o.Id,
                Name = o.Name,
                IsCorrect = o.IsCorrect
            }).ToList(),
            IsActive = entity.IsActive,
            IsSynced = entity.SourceKey != null,
            Version = entity.Version,
            CreatedAt = entity.CreatedAt,
            UpdatedAt = entity.UpdatedAt,
            Progress = entity.Progress is null ? null : QuestionReviewMapper.ToProgressDto(entity.Progress, leechLapses),
        };
    }
    
    public static QuestionReducedDto ToReducedDto(Question entity)
    {
        return ToReducedDto(entity, entity.Options.OrderBy(o => o.Position));
    }

    // Options in the given order, without telling which ones are right
    public static QuestionReducedDto ToReducedDto(Question entity, IEnumerable<Option> orderedOptions)
    {
        return new QuestionReducedDto()
        {
            Id = entity.Id,
            Title = entity.Title,
            QuestionType = entity.QuestionType,
            Options = orderedOptions.Select(o => new OptionResponseDto
            {
                Id = o.Id,
                Name = o.Name
            }).ToList()
        };
    }
    
    public static void ApplyUpdate(Question entity, QuestionUpdateDto dto)
    {
        if (dto.Title is not null)
            entity.Title = dto.Title;

        if (dto.Answer is not null)
            entity.Answer = dto.Answer;
        
        if (dto.QuestionDifficulty is QuestionDifficulty diff)
            entity.QuestionDifficulty = diff;
        
        if (dto.Explanation is not null)
            entity.Explanation = dto.Explanation;

        entity.Version++; 
        entity.UpdatedAt = DateTime.UtcNow;
    }
}