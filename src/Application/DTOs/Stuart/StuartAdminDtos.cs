namespace Application.DTOs.Stuart;

// An account whose Stuart chat was closed too often: what tripped it, never what was written
public record StuartFlaggedUserDto(
    Guid UserId,
    string? Email,
    DateTime? FlaggedAt,
    DateTime? BlockedUntil,
    DateTime? CooldownUntil,
    int Closures,
    IReadOnlyDictionary<string, int> Categories);
