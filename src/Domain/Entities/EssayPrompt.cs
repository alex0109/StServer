using System.ComponentModel.DataAnnotations;
using Domain.Utility.Essay;

namespace Domain.Entities;

// A library topic for essays, managed by admins. Written in the essay's language
public class EssayPrompt
{
    public const int MaxTitleLength = 160;

    public Guid Id { get; set; }
    // Topics shipped with the app have a stable key, so seeding them twice adds nothing
    [MaxLength(64)]
    public string? SeedKey { get; set; }
    [MaxLength(MaxTitleLength)]
    public required string Title { get; set; }
    [MaxLength(Essay.MaxTaskLength)]
    public required string Text { get; set; }
    [MaxLength(8)]
    public required string Language { get; set; }
    [MaxLength(2)]
    public string? Level { get; set; }
    public EssayTaskType TaskType { get; set; }
    [MaxLength(32)]
    public string? Format { get; set; }
    public int? MinWords { get; set; }
    public int? MaxWords { get; set; }
    public int? TimeLimitMinutes { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}
