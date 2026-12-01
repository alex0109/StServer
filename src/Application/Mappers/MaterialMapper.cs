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

    public static MaterialResponseDto ToDto(Material entity)
    {
        return new MaterialResponseDto
        {
            Id = entity.Id,
            AssessmentId = entity.Assessments.FirstOrDefault()?.Id,
            Deadline = entity.Deadline,
            Title = entity.Title,
            Type = entity.Type,
            MaterialTags = entity.MaterialTags
                .Select(mt => new TagResponseDto
                {
                    Id = mt.Tag.Id,
                    Name = mt.Tag.Name,
                    Color = mt.Tag.Color,
                })
                .ToList(),
            Notes = entity.Notes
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
                .ToList(),
            Link = entity.Link,
            Status = entity.Status,
            CreatedAt = entity.CreatedAt,
            UpdatedAt = entity.UpdatedAt,
            Content = RichTextJson.Parse(entity.Content),
            Version = entity.Version,
            IsActive =  entity.IsActive,
            IsImported = entity.ImportedFromMaterialId is not null || entity.ImportedFromLibraryItemId is not null,
            IsFromLibrary = entity.ImportedFromLibraryItemId is not null,
            IsLocked = entity.LockedAt is not null,
            LibraryItemId = entity.ImportedFromLibraryItemId,
            SourceRemoved = entity.SyncSourceGoneAt is not null,
            ImportedAt = entity.ImportedAt
        };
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