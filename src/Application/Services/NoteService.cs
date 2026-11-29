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
    

    public NoteService(
        INoteRepository repo,
        IUserContext user,
        ILimitLock limitLock,
        IContentLimits? limits = null,
        IMaterialActivityRecorder? activity = null)
    {
        _repo = repo;
        _user = user;
        _limitLock = limitLock;
        _limits = limits ?? ContentLimits.Free();
        _activity = activity;
    }

    public async Task<List<NoteResponseDto>> GetAllAsync(Guid materialId)
    {
        var notes = await _repo.GetAllAsync(materialId, _user.UserId);
        
        return notes.Select(NoteMapper.ToDto).ToList();
    }

    public async Task<NoteResponseDto?> GetByIdAsync(Guid noteId, Guid materialId)
    {
        var note = await _repo.GetByIdAsync(noteId, materialId, _user.UserId);

        if (note is null)
            return null;
        
        return NoteMapper.ToDto(note);
    }

    public async Task<NoteResponseDto?> CreateAsync(Guid materialId, NoteCreateDto dto)
    {
        ContentRules.EnsureTitle(dto.Title, ContentRules.MaxNoteTitleLength, "Note");

        if (!await _repo.MaterialExistsAsync(materialId, _user.UserId))
            return null;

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