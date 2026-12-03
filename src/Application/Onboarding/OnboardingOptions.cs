namespace Application.Onboarding;

// Off by default; preview users see it before everyone
public class OnboardingOptions
{
    public const string SectionName = "Onboarding";

    public bool Enabled { get; set; }
    public List<Guid> PreviewUserIds { get; set; } = [];

    public bool IsOnFor(Guid userId) => Enabled || PreviewUserIds.Contains(userId);
}
