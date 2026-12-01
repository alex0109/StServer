using System.ComponentModel.DataAnnotations;

namespace Domain.Entities;

public class Option
{
    public Guid Id { get; set; }
    public Guid QuestionId { get; set; }
    public Question Question { get; set; } = null!;
    [MaxLength(500)]
    public required string Name { get; set; }
    public int Position { get; set; }
    public bool IsCorrect { get; set; }
    // Key of the element in the source the copy follows (library snapshot or material); null for the user's own rows
    public Guid? SourceKey { get; set; }
}