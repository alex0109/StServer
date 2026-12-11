using System.Text.Json;
using Application.Ai;
using Application.Ai.Prompts;
using Application.Ai.Text;
using Application.Constants;
using Application.Content;
using Application.DTOs.Ai;
using Application.DTOs.Dictionary;
using Application.DTOs.Material;
using Application.DTOs.RichTextDocument;
using Application.Exceptions;
using Application.Interfaces;
using Application.Languages;
using Application.Mappers;
using Application.Materials;
using Application.Observability;
using Application.Profile;
using Domain.Entities;
using Domain.Utility.Material;
using Domain.Utility.Note;

namespace Application.Services.Ai;

// "Make me a material about…": the AI writes notes, questions for each note and a dictionary, and they are saved as
// the user's own material. A request that only got questions back made nothing and takes nothing from the quota
public class MaterialGenerationService : IMaterialGenerationService
{
    private const int MinRequestLength = 3;

    private readonly IAiService _ai;
    private readonly IMaterialRepository _materials;
    private readonly IOptionService _optionService;
    private readonly IUserContext _user;
    private readonly ILimitLock _limitLock;
    private readonly IContentLimits _limits;
    private readonly IUserProfileRepository? _profiles;

    public MaterialGenerationService(
        IAiService ai,
        IMaterialRepository materials,
        IOptionService optionService,
        IUserContext user,
        ILimitLock limitLock,
        IContentLimits? limits = null,
        IUserProfileRepository? profiles = null)
    {
        _ai = ai;
        _materials = materials;
        _optionService = optionService;
        _user = user;
        _limitLock = limitLock;
        _limits = limits ?? ContentLimits.Free();
        _profiles = profiles;
    }

    public async Task<MaterialGenerateResultDto> GenerateAsync(MaterialGenerateDto dto, CancellationToken cancellationToken = default)
    {
        var request = dto.Request?.Trim() ?? string.Empty;
        if (request.Length is < MinRequestLength or > MaterialGenerationPrompt.MaxRequestLength)
            throw new BadRequestException($"Request must be {MinRequestLength} to {MaterialGenerationPrompt.MaxRequestLength} characters long");
        if (dto.RequestId == Guid.Empty)
            throw new BadRequestException("Request id can't be empty");

        var answers = (dto.Answers ?? [])
            .Select(x => new MaterialAnswer(x.Question?.Trim() ?? "", x.Answer?.Trim() ?? ""))
            .Where(x => x.Question.Length > 0 && x.Answer.Length > 0)
            .ToList();
        if (answers.Count > MaterialGenerationPrompt.MaxClarifyingQuestions
            || answers.Any(x => x.Question.Length > MaterialGenerationPrompt.MaxAnswerLength || x.Answer.Length > MaterialGenerationPrompt.MaxAnswerLength))
            throw new BadRequestException("Too many or too long answers");

        var userId = _user.UserId;

        // A retry of a generate that already went through gets its material, not a second AI request
        if (await _materials.GetByCreateRequestAsync(userId, dto.RequestId) is { } made) return Made(made);

        // A full account learns it before the AI is paid
        await _limits.EnsureMaterialPlaceAsync(userId, libraryCopy: false);

        // The model may ask once; answers or a skip mean it writes
        var mayAsk = answers.Count == 0 && !dto.SkipQuestions;
        var (context, appLanguage) = await ContextAsync(userId, dto.Locale);
        var prompt = new MaterialGenerationPrompt(request, answers, mayAsk, context);
        var generated = (await _ai.RunAsync(
                prompt,
                new AiUnits<GeneratedMaterial>(1, Used: x => x.AsksFirst ? 0 : 1),
                x => x.AsksFirst || x.Notes.Count > 0,
                "AI could not write a material for this request",
                cancellationToken))
            .Value;

        if (generated.AsksFirst)
        {
            return new MaterialGenerateResultDto
            {
                Questions = generated.Clarify
                    .Select(x => new ClarifyingQuestionDto { Text = x.Text, Options = [..x.Options] })
                    .ToList(),
            };
        }

        // The user's creates take turns, so a retry that raced this one finds its material
        await using var limitLock = await _limitLock.AcquireAsync(LimitScope.Materials, userId);
        if (await _materials.GetByCreateRequestAsync(userId, dto.RequestId) is { } twin) return Made(twin);
        await _limits.EnsureMaterialPlaceAsync(userId, libraryCopy: false);

        var material = ToMaterial(generated, request, userId, dto.RequestId, appLanguage);
        await _limits.EnsureStorageAsync(userId, material.Notes.Sum(x => (long)(x.TextContent?.RootElement.GetRawText().Length ?? 0)));

        await _materials.AddAsync(material);
        await _materials.SaveChangesAsync();
        await limitLock.CommitAsync();
        AppMetrics.MaterialCreated("ai");

        return Made(material);
    }

    // The settings the prompt reads, and the interface language for the names the app gives
    private async Task<(MaterialGenerationContext Context, string AppLanguage)> ContextAsync(Guid userId, string? locale)
    {
        var profile = _profiles is null ? null : await _profiles.GetAsync(userId);
        var appLanguage = MaterialTemplates.LanguageOf(locale, profile?.InterfaceLanguage);

        return (new MaterialGenerationContext(
            ProfileLanguages.PromptName(appLanguage) ?? "English",
            LanguageCodes.PromptName(LanguageCodes.Normalize(profile?.StudyLanguage)),
            LanguageCodes.PromptName(LanguageCodes.Normalize(profile?.NativeLanguage))), appLanguage);
    }

    // Notes keep the model's order a millisecond apart, questions point at the note they were written for
    private Material ToMaterial(GeneratedMaterial generated, string request, Guid userId, Guid requestId, string appLanguage)
    {
        var title = generated.Title.Length > 0 ? generated.Title : request;
        if (title.Length > ContentRules.MaxMaterialTitleLength) title = title[..(ContentRules.MaxMaterialTitleLength - 1)].TrimEnd() + "…";

        var material = MaterialMapper.ToEntity(new MaterialCreateDto
        {
            Title = title,
            Type = generated.Type,
            Status = MaterialStatus.tolearn,
        }, userId);
        material.CreateRequestId = requestId;
        material.Assessments.Add(AssessmentMapper.ToEntity(material.Id, userId));

        var now = material.CreatedAt;
        var order = 0;
        foreach (var generatedNote in generated.Notes)
        {
            var note = new Note
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                MaterialId = material.Id,
                Title = generatedNote.Title,
                Type = NoteType.text,
                // Stored in the same shape as notes saved from the editor
                TextContent = RichTextJson.ToStored(RichTextConverter.FromSections(generatedNote.Sections)),
                Order = order++,
                CreatedAt = now.AddMilliseconds(order),
                UpdatedAt = now,
            };
            material.Notes.Add(note);

            foreach (var question in generatedNote.Questions)
                material.Questions.Add(GeneratedQuestionMapper.ToEntity(question, material.Id, note.Id, userId, _optionService));
        }

        if (generated.Words.Count > 0)
        {
            var dictionary = new Dictionary
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                MaterialId = material.Id,
                // Named like a template's dictionary, in the app's language: the model's "German" read as English
                Title = MaterialTemplates.WordsTitle(appLanguage),
                Language = LanguageCodes.Normalize(generated.WordsLanguage),
                CreatedAt = now,
                UpdatedAt = now,
            };

            var position = 0;
            foreach (var word in generated.Words)
            {
                dictionary.Entries.Add(DictionaryMapper.ToEntryEntity(new DictionaryEntryCreateDto
                {
                    Term = word.Term,
                    Translation = word.Translation,
                    Transcription = word.Transcription,
                    PartOfSpeech = word.PartOfSpeech,
                    Article = word.Article,
                    Example = word.Example,
                    ExampleTranslation = word.ExampleTranslation,
                }, dictionary.Id, ++position));
            }

            material.Dictionaries.Add(dictionary);
        }

        return material;
    }

    // Opens on the first note, where learning starts
    private static MaterialGenerateResultDto Made(Material material)
    {
        var firstNote = material.Notes.OrderBy(x => x.Order).ThenBy(x => x.CreatedAt).FirstOrDefault();
        var created = MaterialMapper.Fill(new MaterialCreateResponseDto
        {
            Title = material.Title,
            Type = material.Type,
            Status = material.Status,
            IsActive = material.IsActive,
            FirstScreen = firstNote is null ? MaterialFirstScreen.Questions : MaterialFirstScreen.Note,
            StartNoteId = firstNote?.Id,
            // A dictionary next to the note would open in its place; it is one tap away in the list
            StartDictionaryId = firstNote is null ? material.Dictionaries.OrderBy(x => x.CreatedAt).FirstOrDefault()?.Id : null,
        }, material);

        return new MaterialGenerateResultDto
        {
            Material = created,
            NotesCreated = material.Notes.Count,
            QuestionsCreated = material.Questions.Count,
            WordsCreated = material.Dictionaries.Sum(x => x.Entries.Count),
        };
    }
}
