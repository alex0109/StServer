using Application.DTOs.Ai;
using Application.DTOs.Essay;
using Application.DTOs.Podcast;
using Application.Interfaces;

namespace Api.Endpoints;

// Every AI feature in one place: removing AI from the API means removing this group
public static class AiEndpoints
{
    public static void MapAiEndpoints(this WebApplication app)
    {
        // Every request here may cost money: a tighter window than the rest of the API, and a cap on
        // how many run at once per user
        var aiGroup = app.MapGroup("api/ai")
            .RequireAuthorization()
            .RequireRateLimiting("ai");

        aiGroup.MapGet("/usage", GetUsage);
        // While a word is typed into a dictionary: a suggested translation, or why there is none
        aiGroup.MapPost("/translate", TranslateWord);
        aiGroup.MapPost("/materials/{materialId:guid}/questions", GenerateQuestions);
        aiGroup.MapPost("/dictionaries/{dictionaryId:guid}/entries", GenerateEntries);
        aiGroup.MapPost("/materials/{materialId:guid}/notes/{noteId:guid}/summary", GenerateSummary);
        aiGroup.MapPost("/attempts/{attemptId:guid}/explanations", ExplainMistakes);
        aiGroup.MapPost("/materials/{materialId:guid}/notes/{noteId:guid}/essay-review", ReviewEssay);
        // Everyday examples for a dictionary word; nothing is saved
        aiGroup.MapPost("/dictionaries/entries/{entryId:guid}/explanation", ExplainWord);
        // A podcast of a material: the script is written now, the voices are recorded in the background
        aiGroup.MapPost("/materials/{materialId:guid}/podcast", GeneratePodcast);
        aiGroup.MapPost("/materials/{materialId:guid}/podcast/retry", RetryPodcast);
        aiGroup.MapPost("/materials/{materialId:guid}/video", ProcessVideo);
        // A new essay topic; not stored, it becomes the task of the essay made from it
        aiGroup.MapPost("/essay-topics", GenerateEssayTopic);

        static async Task<IResult> GenerateEssayTopic(
            EssayTopicGenerateDto dto,
            IEssayTopicService service,
            IEssayService essays,
            CancellationToken cancellationToken)
        {
            if (!essays.IsOn) return TypedResults.NotFound();
            return TypedResults.Ok(await service.GenerateAsync(dto, cancellationToken));
        }

        static async Task<IResult> TranslateWord(WordTranslateDto dto, IWordTranslationService service, CancellationToken cancellationToken) =>
            TypedResults.Ok(await service.TranslateAsync(dto, cancellationToken));

        static async Task<IResult> GetUsage(IAiUsageService service, IUserContext user)
        {
            return TypedResults.Ok(await service.GetUsageAsync(user.UserId));
        }

        static async Task<IResult> GenerateQuestions(
            Guid materialId,
            QuestionGenerateDto dto,
            IQuestionGenerationService service,
            CancellationToken cancellationToken)
        {
            var result = await service.GenerateAsync(materialId, dto, cancellationToken);

            if (result is null) return TypedResults.NotFound();

            return TypedResults.Ok(result);
        }

        static async Task<IResult> GenerateEntries(
            Guid dictionaryId,
            DictionaryEntriesGenerateDto dto,
            IDictionaryGenerationService service,
            CancellationToken cancellationToken)
        {
            var result = await service.GenerateAsync(dictionaryId, dto, cancellationToken);

            if (result is null) return TypedResults.NotFound();

            return TypedResults.Ok(result);
        }

        static async Task<IResult> GenerateSummary(
            Guid materialId,
            Guid noteId,
            ISummaryGenerationService service,
            CancellationToken cancellationToken)
        {
            var result = await service.GenerateAsync(materialId, noteId, cancellationToken);

            if (result is null) return TypedResults.NotFound();

            return TypedResults.Ok(result);
        }

        static async Task<IResult> ExplainMistakes(
            Guid attemptId,
            IMistakeExplanationService service,
            CancellationToken cancellationToken)
        {
            var result = await service.ExplainAsync(attemptId, cancellationToken);

            if (result is null) return TypedResults.NotFound();

            return TypedResults.Ok(result);
        }

        static async Task<IResult> ReviewEssay(
            Guid materialId,
            Guid noteId,
            IEssayReviewService service,
            CancellationToken cancellationToken)
        {
            var result = await service.ReviewAsync(materialId, noteId, cancellationToken);

            if (result is null) return TypedResults.NotFound();

            return TypedResults.Ok(result);
        }

        static async Task<IResult> ExplainWord(
            Guid entryId,
            IWordExplanationService service,
            CancellationToken cancellationToken)
        {
            var result = await service.ExplainAsync(entryId, cancellationToken);

            return result is null ? TypedResults.NotFound() : TypedResults.Ok(result);
        }

        static async Task<IResult> GeneratePodcast(
            Guid materialId,
            PodcastGenerateDto dto,
            IPodcastService service,
            CancellationToken cancellationToken)
        {
            var result = await service.GenerateAsync(materialId, dto, cancellationToken);

            return result is null ? TypedResults.NotFound() : TypedResults.Ok(result);
        }

        static async Task<IResult> ProcessVideo(Guid materialId, IVideoService service, CancellationToken cancellationToken)
        {
            var result = await service.ProcessAsync(materialId, cancellationToken);

            return result is null ? TypedResults.NotFound() : TypedResults.Ok(result);
        }

        static async Task<IResult> RetryPodcast(Guid materialId, IPodcastService service)
        {
            var result = await service.RetryAsync(materialId);

            return result is null ? TypedResults.NotFound() : TypedResults.Ok(result);
        }
    }
}
