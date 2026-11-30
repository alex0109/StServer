using Application.MaterialHistory;
using Application.Constants;
using Application.Content;
using Application.DTOs.Note;
using Application.Essays;
using Application.Exceptions;
using Application.Interfaces;
using Application.Mappers;
using Domain.Utility.Note;

namespace Application.Services;

public class NoteService : INoteService
{
    private readonly INoteRepository _repo;
    private readonly IContentLimits _limits;
    private readonly IMaterialActivityRecorder? _activity;
    private readonly IUserContext _user;
    private readonly ILimitLock _limitLock;
    private readonly EssaysOptions? _essays;
    private readonly IEssayRepository? _essayRepo;

    public NoteService(
        INoteRepository repo,
        IUserContext user,
        ILimitLock limitLock,
        IContentLimits? limits = null,
        IMaterialActivityRecorder? activity = null,
        EssaysOptions? essays = null,
        IEssayRepository? essayRepo = null)
    {
        _repo = repo;
        _user = user;
        _limitLock = limitLock;
        _limits = limits ?? ContentLimits.Free();
        _activity = activity;
        _essays = essays;
        _essayRepo = essayRepo;
    }

    // With the essays section on, essays are written there; an essay note shows where it moved
    private bool EssaysOn => _essays?.IsOnFor(_user.UserId) == true;

    private async Task<List<NoteResponseDto>> WithMovedEssaysAsync(List<NoteResponseDto> notes)
    {
        if (!EssaysOn || _essayRepo is null) return notes;

        var essayNotes = notes.Where(x => x.Type == NoteType.essay).Select(x => x.Id).ToList();
        if (essayNotes.Count == 0) return notes;

        var moved = await _essayRepo.GetEssayIdsForNotesAsync(essayNotes);
        foreach (var note in notes)
            if (moved.TryGetValue(note.Id, out var essayId)) note.MovedToEssayId = essayId;

        return notes;
    }

    public async Task<List<NoteResponseDto>> GetAllAsync(Guid materialId)
    {
        var notes = await _repo.GetAllAsync(materialId, _user.UserId);
        
        return await WithMovedEssaysAsync(notes.Select(NoteMapper.ToDto).ToList());
    }

    public async Task<NoteResponseDto?> GetByIdAsync(Guid noteId, Guid materialId)
    {
        var note = await _repo.GetByIdAsync(noteId, materialId, _user.UserId);

        if (note is null)
            return null;
        
        return (await WithMovedEssaysAsync([NoteMapper.ToDto(note)]))[0];
    }

    public async Task<NoteResponseDto?> CreateAsync(Guid materialId, NoteCreateDto dto)
    {
        ContentRules.EnsureTitle(dto.Title, ContentRules.MaxNoteTitleLength, "Note");

        if (!await _repo.MaterialExistsAsync(materialId, _user.UserId))
            return null;

        if (dto.Type == NoteType.essay && EssaysOn)
            throw new BadRequestException("Essays are written in the essays section now");

        await using var limitLock = await _limitLock.AcquireAsync(LimitScope.Notes, materialId);

        var max = (await _limits.ForUserAsync(_user.UserId)).NotesPerMaterial;
        var count = await _repo.CountByUserIdAsync(materialId, _user.UserId);

        if (count >= max)
        {
            throw new LimitExceededException($"Notes limit reached: {max} per material");
        }

        // Checked under the same lock, the unique index is the last line of defence
        if (dto.Type == NoteType.summary && await _repo.SummaryExistsAsync(materialId))
        {
            throw new ConflictException("Material already has a summary");
        }
        
        var note = NoteMapper.ToEntity(dto, materialId, _user.UserId);
        await _repo.AddAsync(note);
        _activity?.Record(MaterialActivities.NoteCreated(note));

        await _repo.SaveChangesAsync();
        await limitLock.CommitAsync();
        
        return NoteMapper.ToDto(note);
    }

    public async Task<NoteResponseDto?> UpdateAsync(Guid noteId, Guid materialId, NoteUpdateDto dto)
    {
        var note = await _repo.GetByIdAsync(
            noteId,
            materialId,
            _user.UserId);

        if (note is null)
            return null;

        // A moved essay is written in the essays section: two copies edited apart would drift
        if (note.Type == NoteType.essay && EssaysOn && _essayRepo is not null
            && (await _essayRepo.GetEssayIdsForNotesAsync([note.Id])).Count > 0)
            throw new BadRequestException("This essay moved to the essays section");

        if (dto.EssayTask?.Trim().Length > EssayRules.MaxTaskLength)
            throw new BadRequestException($"The essay task is longer than {EssayRules.MaxTaskLength} characters");

        if (!string.IsNullOrWhiteSpace(dto.EssayFormat) && !EssayFormat.TryParse(dto.EssayFormat, out _))
            throw new BadRequestException("Unknown essay format");

        ContentRules.EnsureTitle(dto.Title, ContentRules.MaxNoteTitleLength, "Note");
        var contentSize = ContentRules.EnsureRichText(dto.TextContent, "The note text")
                          + ContentRules.EnsureDrawing(dto.DrawingContent);
        await _limits.EnsureStorageAsync(_user.UserId, contentSize);

        NoteMapper.ApplyUpdate(note, dto);

        await _repo.SaveChangesAsync();

        return NoteMapper.ToDto(note);
    }

    public async Task<bool> DeleteAsync(Guid noteId, Guid materialId)
    {
        var result = await _repo.DeleteAsync(noteId, materialId, _user.UserId);
        
        await _repo.SaveChangesAsync();

        return result;
    }
}