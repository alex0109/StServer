namespace Application.MaterialHistory;

// Feature flag of material history and share cards. The activity log is recorded either way; this only
// hides the history API and UI. PreviewUserIds see it while it is off, to try it in production first
public class MaterialHistoryOptions
{
    public const string SectionName = "MaterialHistory";

    public bool Enabled { get; set; }
    public bool CardsEnabled { get; set; }
    public List<Guid> PreviewUserIds { get; set; } = [];

    public bool IsOnFor(Guid userId) => Enabled || PreviewUserIds.Contains(userId);

    public bool CardsOnFor(Guid userId) => IsOnFor(userId) && (CardsEnabled || PreviewUserIds.Contains(userId));
}
