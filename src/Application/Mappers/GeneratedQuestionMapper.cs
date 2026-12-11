using Application.Ai.Prompts;
using Application.DTOs.Option;
using Application.DTOs.Question;
using Application.Interfaces;
using Domain.Entities;
using Domain.Utility.Question;

namespace Application.Mappers;

// A question written by AI becomes a question the same way a typed one does: same mappers, same option rules
public static class GeneratedQuestionMapper
{
    public static Question ToEntity(GeneratedQuestion generated, Guid materialId, Guid? noteId, Guid userId, IOptionService optionService)
    {
        switch (generated.Type)
        {
            case QuestionType.Options:
                var optionsQuestion = QuestionMapper.ToEntityOptionsQuestion(new OptionQuestionCreateDto
                {
                    MaterialId = materialId,
                    NoteId = noteId,
                    Title = generated.Title,
                    QuestionDifficulty = generated.Difficulty,
                    Explanation = generated.Explanation,
                    Options = [],
                }, materialId, userId);

                optionsQuestion.Options = new List<Option>();
                optionService.SyncOptions(optionsQuestion, generated.Options
                    .Select(x => new OptionUpdateDto { Name = x.Name, IsCorrect = x.IsCorrect })
                    .ToList());

                return optionsQuestion;

            case QuestionType.TrueFalse:
                var trueFalseQuestion = QuestionMapper.ToEntityTrueFalseQuestion(new TrueFalseQuestionCreateDto
                {
                    MaterialId = materialId,
                    NoteId = noteId,
                    Title = generated.Title,
                    QuestionDifficulty = generated.Difficulty,
                    Explanation = generated.Explanation,
                    IsTrue = generated.IsTrue,
                }, materialId, userId);

                optionService.SetTrueFalseOptions(trueFalseQuestion, generated.IsTrue);

                return trueFalseQuestion;

            default:
                return QuestionMapper.ToEntityOpenQuestion(new OpenQuestionCreateDto
                {
                    MaterialId = materialId,
                    NoteId = noteId,
                    Title = generated.Title,
                    Answer = generated.Answer!,
                    QuestionDifficulty = generated.Difficulty,
                    Explanation = generated.Explanation,
                }, materialId, userId);
        }
    }
}
