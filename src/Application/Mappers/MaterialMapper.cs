using System.Text.Json;
using Domain.Entities;
using Application.DTOs.RichTextDocument;
using Application.DTOs.Material;
using Application.DTOs.Note;
using Application.DTOs.Tag;
using Domain.Utility.Material;

namespace Application.Mappers;

public static class MaterialMapper
{
    public static Material ToEntity(MaterialCreateDto dto, Guid userId)
    {
        return new Material
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Title = dto.Title,
            Type = dto.Type,
            Status = dto.Status,
            IsActive = true,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        };
    }

    public static MaterialResponseDto ToDto(Material entity) => Fill(new MaterialResponseDto
    {
        Title = entity.Title,
        Type = entity.Type,
        Status = entity.Status,
        IsActive = entity.IsActive,
    }, entity);

    // Every field of a material's answer, also for answers that add their own
    public static T Fill<T>(T dto, Material entity) where T : MaterialResponseDto
    {
        dto.Id = entity.Id;
        dto.AssessmentId = entity.Assessments.FirstOrDefault(a => a.UserId == entity.UserId)?.Id;
        dto.Deadline = entity.Deadline;
        dto.Title = entity.Title;
        dto.Type = entity.Type;
        dto.MaterialTags = entity.MaterialTags
            .Select(mt => new TagResponseDto
            {
                Id = mt.Tag.Id,
                Name = mt.Tag.Name,
                Color = mt.Tag.Color,
            })
            .ToList();
        dto.Notes = entity.Notes
            .Select(m => new NoteResponseDto()
            {
                Id = m.Id,
                MaterialId = m.MaterialId,
                Title = m.Title,
                Type = m.Type,
                TextContent = RichTextJson.Parse(m.TextContent),
                DrawingContent = m.DrawingContent,
                Order = m.Order,
                IsSynced = m.SourceKey != null,
                CreatedAt = m.CreatedAt,
                UpdatedAt = m.UpdatedAt
            })
            .ToList();
        dto.Link = entity.Link;
        dto.Status = entity.Status;
        dto.CreatedAt = entity.CreatedAt;
        dto.UpdatedAt = entity.UpdatedAt;
        dto.Content = RichTextJson.Parse(entity.Content);
        dto.Version = entity.Version;
        dto.IsActive =  entity.IsActive;
        dto.IsImported = entity.ImportedFromMaterialId is not null || entity.ImportedFromLibraryItemId is not null;
        dto.IsFromLibrary = entity.ImportedFromLibraryItemId is not null;
        dto.IsLocked = entity.LockedAt is not null;
        dto.LibraryItemId = entity.ImportedFromLibraryItemId;
        dto.SourceRemoved = entity.SyncSourceGoneAt is not null;
        dto.IsFromGroup = entity.SyncSourceType == Domain.Utility.Material.SyncSourceType.Material;
        dto.ImportedAt = entity.ImportedAt;
        return dto;
    }
    
    public static void ApplyUpdate(Material entity, MaterialUpdateDto dto)
    {
        if (dto.Title is not null)
            entity.Title = dto.Title;

        if (dto.Type is MaterialType type)
            entity.Type = type;

        if (dto.Link is not null)
            entity.Link = dto.Link;

        // Cleaned before it's stored: links and images may only point to the web
        if (dto.Content is not null)
            entity.Content = RichTextJson.ToStored(dto.Content);

        if (dto.Status is MaterialStatus status)
            entity.Status = status;

        entity.Version++; 
        entity.UpdatedAt = DateTime.UtcNow;
    }
}