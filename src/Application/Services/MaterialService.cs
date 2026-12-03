using Application.Sync;
using Application.MaterialHistory;
using Application.Constants;
using Application.Content;
using Application.DTOs.Material;
using Application.Exceptions;
using Application.Interfaces;
using Application.Mappers;
using Application.Materials;
using Application.Observability;
using Domain.Utility.Material;

namespace Application.Services;

public class MaterialService : IMaterialService
{
    private readonly IMaterialRepository _repo;
    private readonly IContentLimits _limits;
    private readonly IAssessmentRepository _assessmentRepo;
    private readonly IUserContext _user;
    private readonly ILimitLock _limitLock;
    private readonly IPodcastRepository? _podcasts;
    private readonly IAudioStorage? _audio;
    private readonly IMaterialActivityRecorder? _activity;
    private readonly IUserProfileRepository? _profiles;

    public MaterialService(
        IMaterialRepository repo,
        IAssessmentRepository assessmentRepo,
        IUserContext user,
        ILimitLock limitLock,
        IContentLimits? limits = null,
        IPodcastRepository? podcasts = null,
        IAudioStorage? audio = null,
        IMaterialActivityRecorder? activity = null,
        IUserProfileRepository? profiles = null)
    {
        _profiles = profiles;
        _repo = repo;
        _assessmentRepo = assessmentRepo;
        _user = user;
        _limitLock = limitLock;
        _podcasts = podcasts;
        _audio = audio;
        _limits = limits ?? ContentLimits.Free(repo);
        _activity = activity;
    }

    public async Task<List<MaterialResponseDto>> GetAllAsync()
    {
        var materials = await _repo.GetAllAsync(_user.UserId);
        
        return materials.Select(MaterialMapper.ToDto).ToList();
    }

    public Task<List<MaterialResponseDto>> GetListAsync()
    {
        return _repo.GetListAsync(_user.UserId);
    }

    public async Task<MaterialResponseDto?> GetByIdAsync(Guid materialId)
    {
        var material = await _repo.GetByIdAsync(materialId, _user.UserId);

        if (material is null)
            return null;
        
        return MaterialMapper.ToDto(material);
    }

    // A material made from scratch starts with its type's template; copies and imports never get one
    public async Task<MaterialCreateResponseDto> CreateAsync(MaterialCreateDto materialCreateDto)
    {
        EnsureKnownType(materialCreateDto.Type);
        ContentRules.EnsureTitle(materialCreateDto.Title, ContentRules.MaxMaterialTitleLength, "Material");
        if (materialCreateDto.RequestId == Guid.Empty)
            throw new BadRequestException("Request id can't be empty");

        var info = MaterialTypeRegistry.For(materialCreateDto.Type);

        // The user's creates take turns, so a retry always finds the first one's material
        await using var limitLock = await _limitLock.AcquireAsync(LimitScope.Materials, _user.UserId);

        if (materialCreateDto.RequestId is Guid requestId
            && await _repo.GetByCreateRequestAsync(_user.UserId, requestId) is { } made)
        {
            return Created(made, MaterialTypeRegistry.For(made.Type),
                made.Notes.FirstOrDefault()?.Id, made.Dictionaries.OrderBy(x => x.CreatedAt).FirstOrDefault()?.Id);
        }

        await _limits.EnsureMaterialPlaceAsync(_user.UserId, libraryCopy: false);

        var material = MaterialMapper.ToEntity(materialCreateDto, _user.UserId);
        material.CreateRequestId = materialCreateDto.RequestId;
        await _repo.AddAsync(material);

        var assessment = AssessmentMapper.ToEntity(material.Id, _user.UserId);
        await _assessmentRepo.AddAssessmentAsync(assessment);

        // Written by the app, not studied: no history events for them
        var language = MaterialTemplates.LanguageOf(materialCreateDto.Locale,
            _profiles is null ? null : (await _profiles.GetAsync(_user.UserId))?.InterfaceLanguage);
        var rows = MaterialTemplates.Apply(material, assessment, info.Template, language, material.CreatedAt);
        if (rows.Note is not null) material.Notes.Add(rows.Note);
        if (rows.Dictionary is not null) material.Dictionaries.Add(rows.Dictionary);

        // One save: the material, its test and its template rows come together or not at all
        await _repo.SaveChangesAsync();
        await limitLock.CommitAsync();
        AppMetrics.MaterialCreated("manual");

        return Created(material, info, rows.Note?.Id, rows.Dictionary?.Id);
    }

    private static MaterialCreateResponseDto Created(Domain.Entities.Material material, MaterialTypeInfo info, Guid? noteId, Guid? dictionaryId) =>
        MaterialMapper.Fill(new MaterialCreateResponseDto
        {
            Title = material.Title,
            Type = material.Type,
            Status = material.Status,
            IsActive = material.IsActive,
            FirstScreen = info.FirstScreen,
            StartNoteId = noteId,
            StartDictionaryId = dictionaryId,
        }, material);

    public IReadOnlyList<MaterialTypeInfoDto> GetTypes() =>
        MaterialTypeRegistry.All
            .Select(x => new MaterialTypeInfoDto { Type = x.Type, Template = x.Template, FirstScreen = x.FirstScreen })
            .ToList();

    public async Task<MaterialResponseDto?> UpdateAsync(Guid materialId, MaterialUpdateDto materialUpdateDto)
    {
        var material = await _repo.GetByIdAsync(
            materialId,
            _user.UserId);

        if (material is null)
            return null;

        // The status is the learner's own; title, type, link and text belong to the source of a locked copy
        if (materialUpdateDto.Title is not null || materialUpdateDto.Type is not null
            || materialUpdateDto.Link is not null || materialUpdateDto.Content is not null)
            SyncedContent.EnsureMaterialEditable(material);

        if (materialUpdateDto.Type is { } type) EnsureKnownType(type);

        // A link is shown as <a href>, so only web addresses: "javascript:" links would run code on click
        if (!string.IsNullOrEmpty(materialUpdateDto.Link) && !IsWebLink(materialUpdateDto.Link))
            throw new BadRequestException("Link must be a web address starting with http:// or https://");

        ContentRules.EnsureTitle(materialUpdateDto.Title, ContentRules.MaxMaterialTitleLength, "Material");
        var contentSize = ContentRules.EnsureRichText(materialUpdateDto.Content, "The material text");
        await _limits.EnsureStorageAsync(_user.UserId, contentSize);

        var statusBefore = material.Status;
        MaterialMapper.ApplyUpdate(material, materialUpdateDto);

        // Finishing a material, or taking it back, is part of its history
        if (MaterialActivities.StatusChanged(material, statusBefore, material.UpdatedAt) is { } change)
            _activity?.Record(change);

        await _repo.SaveChangesAsync();

        return MaterialMapper.ToDto(material);
    }
    
    public async Task<MaterialResponseDto?> AddTagToMaterialAsync(Guid materialId, Guid tagId)
    {
        var material = await _repo.GetByIdAsync(materialId, _user.UserId);

        if (material is null)
            return null;

        // Both sides must be the user's: another user's tag would show its name here and tie their data to ours
        if (!await _repo.TagExistsAsync(tagId, _user.UserId))
            return null;

        material.AddTag(tagId);
        material.UpdatedAt = DateTime.UtcNow;

        await _repo.SaveChangesAsync();

        var updatedMaterial = await _repo.GetByIdAsync(
            materialId,
            _user.UserId
        );
        
        if (updatedMaterial is null)
            return null;
        
        return MaterialMapper.ToDto(updatedMaterial);
    }
    
    public async Task<MaterialResponseDto?> DeleteTagFromMaterialAsync(Guid materialId, Guid tagId)
    {
        var material = await _repo.GetByIdAsync(materialId, _user.UserId);

        if (material is null)
            return null;

        material.RemoveTag(tagId);
        material.UpdatedAt = DateTime.UtcNow;

        await _repo.SaveChangesAsync();

        var updatedMaterial = await _repo.GetByIdAsync(
            materialId,
            _user.UserId
        );
        
        if (updatedMaterial is null)
            return null;
        
        return MaterialMapper.ToDto(updatedMaterial);
    }

    public async Task<MaterialResponseDto?> UnlockAsync(Guid materialId, MaterialUnlockDto dto)
    {
        if (!dto.Confirm)
            throw new BadRequestException("Unlocking can't be undone and must be confirmed");

        var material = await _repo.GetByIdAsync(materialId, _user.UserId);
        if (material is null) return null;

        if (!SyncedContent.IsLocked(material))
            throw new ConflictException("This material is not a locked copy");

        var now = DateTime.UtcNow;
        material.LockedAt = null;
        material.UnlockedAt = now;
        material.UpdatedAt = now;
        await _repo.SaveChangesAsync();

        return MaterialMapper.ToDto(material);
    }

    public async Task<bool> DeleteAsync(Guid materialId)
    {
        // The podcast row goes with the material; its file lives outside the database
        var podcast = _podcasts is null ? null : await _podcasts.GetByMaterialAsync(materialId, _user.UserId);

        var result = await _repo.DeleteAsync(materialId, _user.UserId);
        
        await _repo.SaveChangesAsync();

        if (result && podcast?.AudioPath is { } path && _audio is { IsConfigured: true })
        {
            try
            {
                await _audio.DeleteAsync(path);
            }
            catch
            {
                // The material is gone either way; a leftover file is only storage
            }
        }

        return result;
    }

    public async Task<MaterialStatisticsDto> GetStatisticsAsync()
    {
        var materials = await _repo.GetAllAsync(_user.UserId);

        var statuses = materials.GroupBy(m => m.Status)
            .ToDictionary(g => g.Key, g => g.Count());
            
        var types = materials.GroupBy(m => m.Type)
            .ToDictionary(g => g.Key, g => g.Count());

        var response = new { count = materials.Count, statuses, types };

        return new MaterialStatisticsDto
        {
            Count = materials.Count,
            Statuses = statuses,
            Types = types
        };
    }

    private static bool IsWebLink(string link) =>
        link.Length <= 2048
        && Uri.TryCreate(link.Trim(), UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    // JSON may carry a bare number: 2 belonged to the old "summary" type and others mean nothing
    private static void EnsureKnownType(MaterialType type)
    {
        if (!Enum.IsDefined(type)) throw new BadRequestException("Unknown material type");
    }
}
