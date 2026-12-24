using Application.DTOs.Dictionary;
using Application.DTOs.Essay;
using Application.DTOs.Material;
using Application.DTOs.Question;
using Application.Essays;
using Application.Exceptions;
using Application.Interfaces;
using Domain.Utility.Essay;
using Domain.Utility.Material;
using Domain.Utility.Question;

namespace Application.Services;

// Turns a correction into a word or a card through the same services the user's own words and questions go
// through, so limits, positions and history work as usual. Without a material, the essay's language gets one
// "From my essays" material, which counts as a material (decision 7). A word the user already has in any
// dictionary is not added again (decision 6)
public class EssayLearningService : IEssayLearningService
{
    private static readonly EssayCorrectionCategory[] WordCategories = [EssayCorrectionCategory.Vocabulary, EssayCorrectionCategory.Spelling];

    private readonly IEssayRepository _essays;
    private readonly IMaterialService _materials;
    private readonly IDictionaryService _dictionaries;
    private readonly IQuestionService _questions;
    private readonly IUserContext _user;
    private readonly EssaysOptions _options;
    // Finished sentence drills also break rules; counted together with essays so the number means "pieces of work"
    private readonly ISentenceDrillRepository? _drills;

    public EssayLearningService(
        IEssayRepository essays,
        IMaterialService materials,
        IDictionaryService dictionaries,
        IQuestionService questions,
        IUserContext user,
        EssaysOptions options,
        ISentenceDrillRepository? drills = null)
    {
        _essays = essays;
        _materials = materials;
        _dictionaries = dictionaries;
        _questions = questions;
        _user = user;
        _options = options;
        _drills = drills;
    }

    public async Task<CorrectionDictionaryPreviewDto?> PreviewWordAsync(Guid correctionId)
    {
        var correction = await WordCorrectionAsync(correctionId);
        if (correction is null) return null;

        var userId = _user.UserId;
        var term = Term(correction.Suggestion);
        var existing = await _essays.FindWordAsync(userId, term);

        var materialId = correction.MaterialId
                         ?? (correction.Language is { } language ? await _essays.GetAutoMaterialAsync(userId, language) : null);
        var materialTitle = materialId is { } id
            ? await _essays.GetMaterialTitleAsync(id, userId) ?? ""
            : EssayLearningTexts.MaterialTitle(await _essays.GetInterfaceLanguageAsync(userId), correction.Language ?? "");
        var dictionaries = materialId is { } target ? await _essays.GetDictionariesAsync(target, userId) : [];

        return new CorrectionDictionaryPreviewDto
        {
            Term = term,
            Language = correction.Language,
            Existing = existing is null ? null : new ExistingWordDto
            {
                EntryId = existing.EntryId,
                Term = existing.Term,
                Translation = existing.Translation,
                DictionaryId = existing.DictionaryId,
                DictionaryTitle = existing.DictionaryTitle,
                MaterialId = existing.MaterialId,
                MaterialTitle = existing.MaterialTitle,
            },
            MaterialId = materialId,
            MaterialTitle = materialTitle,
            CreatesMaterial = materialId is null,
            Dictionaries = dictionaries.Select(x => new DictionaryChoiceDto { Id = x.Id, Title = x.Title }).ToList(),
        };
    }

    public async Task<CorrectionWordAddedDto?> AddWordAsync(Guid correctionId, CorrectionToDictionaryDto dto)
    {
        var correction = await WordCorrectionAsync(correctionId);
        if (correction is null) return null;

        var term = dto.Term?.Trim() ?? "";
        var translation = dto.Translation?.Trim() ?? "";
        if (term.Length is 0 or > 200) throw new BadRequestException("A word needs a term of at most 200 characters");
        if (translation.Length is 0 or > 200) throw new BadRequestException("A word needs a translation of at most 200 characters");

        var userId = _user.UserId;
        if (await _essays.FindWordAsync(userId, term) is { } existing)
            throw new DuplicateEntryException(existing.EntryId);

        var (materialId, materialTitle) = await TargetMaterialAsync(correction);
        var dictionaries = await _essays.GetDictionariesAsync(materialId, userId);
        var dictionaryId = dto.DictionaryId is { } chosen && dictionaries.Any(x => x.Id == chosen) ? chosen
            : dictionaries.Count > 0 ? dictionaries[0].Id
            : (await _dictionaries.CreateAsync(materialId, new DictionaryCreateDto
            {
                Title = EssayLearningTexts.DictionaryTitle(await _essays.GetInterfaceLanguageAsync(userId)),
            }))!.Id;

        var entry = await _dictionaries.CreateEntryAsync(dictionaryId, new DictionaryEntryCreateDto
        {
            Term = term,
            Translation = translation,
            Note = Limit(correction.Explanation, 1000),
        }) ?? throw new ConflictException("The dictionary is gone");
        await _essays.SetEntrySourceAsync(entry.Id, correction.CorrectionId);

        return new CorrectionWordAddedDto
        {
            EntryId = entry.Id,
            DictionaryId = dictionaryId,
            MaterialId = materialId,
            MaterialTitle = materialTitle,
        };
    }

    public async Task<CorrectionCardDto?> MakeCardAsync(Guid correctionId)
    {
        var correction = await _essays.GetCorrectionAsync(correctionId, _user.UserId);
        if (correction is null) return null;

        // One card per correction: asking twice gives the same card
        if (await _essays.FindCardAsync(correction.CorrectionId) is { } card)
            return new CorrectionCardDto { QuestionId = card.QuestionId, MaterialId = card.MaterialId, MaterialTitle = card.MaterialTitle, Created = false };

        var (materialId, materialTitle) = await TargetMaterialAsync(correction);
        var site = await _essays.GetInterfaceLanguageAsync(_user.UserId);
        var question = await _questions.CreateOpenQuestionAsync(materialId, new OpenQuestionCreateDto
        {
            MaterialId = materialId,
            Title = EssayLearningTexts.CardTitle(site, correction.Original),
            Answer = Limit(correction.Suggestion, 1000),
            Explanation = correction.Explanation,
            QuestionDifficulty = QuestionDifficulty.Medium,
        }) ?? throw new ConflictException("The material is gone");
        await _essays.SetQuestionSourceAsync(question.Id, correction.CorrectionId);

        return new CorrectionCardDto { QuestionId = question.Id, MaterialId = materialId, MaterialTitle = materialTitle, Created = true };
    }

    public async Task<List<RecurringMistakeDto>> RecurringAsync(string? language)
    {
        if (language is not null && !EssayLanguages.IsKnown(language)) throw new BadRequestException("Unknown essay language");

        var rows = await _essays.GetReviewedCorrectionsAsync(_user.UserId, language);
        // Drill corrections count as their own "pieces", mixed with essays by when they were done
        if (_drills is not null)
            rows = [.. rows, .. await _drills.GetReviewedCorrectionsAsync(_user.UserId, language)];
        return RecurringMistakes.Find(rows, _options.RecurringWindowEssays, _options.RecurringThreshold)
            .Select(x => new RecurringMistakeDto
            {
                Language = x.Language,
                RuleCode = x.RuleCode,
                Category = x.Category,
                Essays = x.Essays,
                Window = _options.RecurringWindowEssays,
                LastSeenAt = x.LastSeenAt,
                Examples = x.Examples.Select(e => new RecurringExampleDto
                {
                    CorrectionId = e.CorrectionId,
                    EssayId = e.EssayId,
                    Original = e.Original,
                    Suggestion = e.Suggestion,
                    Explanation = e.Explanation,
                }).ToList(),
            })
            .ToList();
    }

    // Cards from the latest corrections of one recurring rule, to practise it in the review queue
    public async Task<RecurringCardsDto> MakeRecurringCardsAsync(RecurringCardsRequestDto dto)
    {
        var mistake = (await RecurringAsync(dto.Language)).FirstOrDefault(x => x.RuleCode == dto.RuleCode)
                      ?? throw new BadRequestException("This mistake is not recurring");

        int created = 0, existing = 0;
        Guid? materialId = null;
        foreach (var example in mistake.Examples)
        {
            var card = await MakeCardAsync(example.CorrectionId);
            if (card is null) continue;
            if (card.Created) created++;
            else existing++;
            materialId ??= card.MaterialId;
        }

        return new RecurringCardsDto { Created = created, Existing = existing, MaterialId = materialId };
    }

    public async Task<(Guid MaterialId, string Title)> ResolveLanguageMaterialAsync(string language)
    {
        if (!EssayLanguages.IsKnown(language)) throw new BadRequestException("Unknown language");
        // A drill has no essay of its own: its card goes in the language's shared "From my essays" material
        return await TargetMaterialAsync(new OwnedCorrection(
            Guid.Empty, Guid.Empty, null, language, EssayCorrectionCategory.Grammar, "", "", ""));
    }

    private async Task<OwnedCorrection?> WordCorrectionAsync(Guid correctionId)
    {
        var correction = await _essays.GetCorrectionAsync(correctionId, _user.UserId);
        if (correction is null) return null;
        if (!WordCategories.Contains(correction.Category))
            throw new BadRequestException("Only corrections of words go to the dictionary; make a card instead");
        return correction;
    }

    // The essay's material, or the language's "From my essays" material, made now if needed
    private async Task<(Guid Id, string Title)> TargetMaterialAsync(OwnedCorrection correction)
    {
        var userId = _user.UserId;
        if (correction.MaterialId is { } own)
            return (own, await _essays.GetMaterialTitleAsync(own, userId) ?? "");

        var language = correction.Language ?? throw new BadRequestException("Choose the language of the essay first");
        if (await _essays.GetAutoMaterialAsync(userId, language) is { } auto)
            return (auto, await _essays.GetMaterialTitleAsync(auto, userId) ?? "");

        var title = EssayLearningTexts.MaterialTitle(await _essays.GetInterfaceLanguageAsync(userId), language);
        var created = await _materials.CreateAsync(new MaterialCreateDto
        {
            Title = title,
            Type = MaterialType.practice,
            Status = MaterialStatus.inprocess,
        });

        if (await _essays.TryMarkAutoMaterialAsync(created.Id, userId, language)) return (created.Id, title);

        // Made at the same moment by another request: that one stays
        await _materials.DeleteAsync(created.Id);
        var other = await _essays.GetAutoMaterialAsync(userId, language)
                    ?? throw new ConflictException("The essays material could not be made, try again");
        return (other, await _essays.GetMaterialTitleAsync(other, userId) ?? "");
    }

    private static string Term(string suggestion) => Limit(suggestion.Trim(), 200);

    private static string Limit(string value, int max) => value.Length <= max ? value : value[..max];
}
