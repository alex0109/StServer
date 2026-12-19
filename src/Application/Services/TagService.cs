using System.Text.RegularExpressions;
using Application.Constants;
using Application.DTOs.Material;
using Application.DTOs.Tag;
using Application.Exceptions;
using Application.Interfaces;
using Application.Mappers;
using Domain.Entities;

namespace Application.Services;

public partial class TagService : ITagService
{
    private const int MaxNameLength = 50;

    private readonly ITagRepository _repo;
    private readonly IContentLimits _limits;
    private readonly IUserContext _user;
    private readonly ILimitLock _limitLock;

    public TagService(ITagRepository repo, IUserContext user, ILimitLock limitLock, IContentLimits? limits = null)
    {
        _repo = repo;
        _user = user;
        _limitLock = limitLock;
        _limits = limits ?? ContentLimits.Free();
    }

    public async Task<List<TagResponseDto>?> GetAllTagsAsync()
    {
        var tags = await _repo.GetAllTags(_user.UserId);

        if (tags is null)
        {
            return null;
        }

        return tags.Select(x => TagMapper.ToDto(x)).ToList();
    }

    public async Task<List<MaterialResponseDto>?> GetMaterialsByTagAsync(Guid tagId)
    {
        var materials = await _repo.GetMaterialsByTagAsync(tagId, _user.UserId);

        if (materials is null)
        {
            return null;
        }

        return materials.Select(MaterialMapper.ToDto).ToList();
    }
    
    public async Task<TagResponseDto?> GetByIdAsync(Guid tagId)
    {
        var tag = await _repo.GetTagByIdAsync(tagId, _user.UserId);

        if (tag is null)
            return null;
        
        return TagMapper.ToDto(tag);
    }
    
    public async Task<TagResponseDto> CreateAsync(TagCreateDto dto)
    {
        Validate(dto.Name, dto.Color);

        await using var limitLock = await _limitLock.AcquireAsync(LimitScope.Tags, _user.UserId);

        var max = (await _limits.ForUserAsync(_user.UserId)).Tags;
        var count = await _repo.CountByUserIdAsync(_user.UserId);

        if (count >= max)
        {
            throw new LimitExceededException($"Subject limit reached: {max}");
        }
        
        var entity = TagMapper.ToEntity(dto, _user.UserId);
        
        var response = await _repo.AddTagAsync(entity);

        await _repo.SaveChangesAsync();
        await limitLock.CommitAsync();

        return TagMapper.ToDto(response);
    }
    
    public async Task<TagResponseDto?> UpdateTagAsync(Guid tagId, TagUpdateDto tagDto)
    {
        Validate(tagDto.Name, tagDto.Color);

        var tag = await _repo.GetTagByIdAsync(tagId, _user.UserId);

        if (tag is null)
            return null;
        
        TagMapper.ApplyUpdate(tag, tagDto);

        await _repo.SaveChangesAsync();

        return TagMapper.ToDto(tag);

        
    }
    
    public async Task<bool> DeleteTagAsync(Guid tagId)
    {
        var result = await _repo.DeleteTagAsync(tagId, _user.UserId);
        
        await _repo.SaveChangesAsync();

        return result;
    }

    // The colour goes into the page's styles as it is, so only a hex colour is taken
    private static void Validate(string? name, string? color)
    {
        if (name is { Length: > MaxNameLength })
            throw new BadRequestException($"A subject name is at most {MaxNameLength} characters");

        if (color is not null && !HexColor().IsMatch(color))
            throw new BadRequestException("The colour must be a hex colour like #64748B");
    }

    [GeneratedRegex("^#(?:[0-9a-fA-F]{3}|[0-9a-fA-F]{6})$")]
    private static partial Regex HexColor();
}
