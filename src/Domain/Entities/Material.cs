using System.Text.Json;
using System.ComponentModel.DataAnnotations;
using Domain.Utility.Material;

namespace Domain.Entities;

public class Material
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public ICollection<Question> Questions { get; set; } = new List<Question>();
    public ICollection<Assessment> Assessments { get; set; } = new List<Assessment>();
    public ICollection<Note> Notes { get; set; } = new List<Note>();
    public ICollection<Dictionary> Dictionaries { get; set; } = new List<Dictionary>();
    public ICollection<MaterialFile> MaterialFiles { get; set; } = new List<MaterialFile>();
    public ICollection<MaterialTag> MaterialTags { get; set; } = new List<MaterialTag>();
    public ICollection<MaterialShare> Shares { get; set; } = new List<MaterialShare>();
    // Essays written for this material; they go with it
    public ICollection<Essay> Essays { get; set; } = new List<Essay>();
    [MaxLength(70)]
    public required string Title { get; set; }
    public required MaterialType Type { get; set; }
    public string? Link { get; set; }
    public JsonDocument? Content { get; set; }
    public required MaterialStatus Status { get; set; }
    public required bool IsActive { get; set; } = true;
    public required DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? DeletedAt { get; set; }
    public int Version { get; set; } = 1;
    // Set when the material is a copy imported from a share link, no FK: the source may be deleted
    public Guid? ImportedFromMaterialId { get; set; }
    // Set when the material is a copy of a library material, no FK: it may leave the library
    public Guid? ImportedFromLibraryItemId { get; set; }
    public DateTime? ImportedAt { get; set; }
    // The source a copy follows: its content comes from there and is updated from there while the copy is locked
    public SyncSourceType? SyncSourceType { get; set; }
    public Guid? SyncSourceId { get; set; }
    // Version of the source last applied to the copy, and when
    public int? SyncedVersion { get; set; }
    public DateTime? SyncedAt { get; set; }
    // Set while the copy is locked: rows from the source can't be edited, updates come in. Unlocking is for good
    public DateTime? LockedAt { get; set; }
    public DateTime? UnlockedAt { get; set; }
    // The source is gone (removed from the library): the copy keeps what it has and gets no more updates
    public DateTime? SyncSourceGoneAt { get; set; }
    // Optional date the user wants to be ready by, in their own calendar
    public DateOnly? Deadline { get; set; }
    // Set on the "From my essays" material of one essay language, made when a correction is first turned into a word
    // or a card for an essay without a material. One per user and language
    [MaxLength(8)]
    public string? AutoEssayLanguage { get; set; }
    // The client's id of the request that made it: a retry finds this material instead of making another
    public Guid? CreateRequestId { get; set; }
    
    public void AddTag(Guid tagId)
    {
        if (MaterialTags.Any(x => x.TagId == tagId))
            return;

        MaterialTags.Add(new MaterialTag
        {
            MaterialId = Id,
            TagId = tagId
        });
    }
    
    public void RemoveTag(Guid tagId)
    {
        var materialTag = MaterialTags
            .FirstOrDefault(x => x.TagId == tagId);

        if (materialTag is null)
            return;

        MaterialTags.Remove(materialTag);
    }
}