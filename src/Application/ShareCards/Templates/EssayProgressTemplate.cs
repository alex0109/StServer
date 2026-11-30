using Application.MaterialHistory;
using Domain.Utility.Share;

namespace Application.ShareCards.Templates;

// "My essay: 6.5 → 7.5". The first reviewed score of one essay and its latest; with exact numbers hidden the
// scores show as tens and exam results are left out. Never the essay's title or text
public sealed class EssayProgressTemplate : IShareCardTemplate
{
    public ShareCardTemplate Template => ShareCardTemplate.EssayProgress;
    public int MinMaterials => 0;
    public int MaxMaterials => 0;
    public bool NeedsMilestone => false;
    public RecapKind? Period => null;
    public bool NeedsEssay => true;

    public ShareCardSnapshot Build(CardInput input)
    {
        var essay = input.Essay ?? throw new InvalidOperationException("An essay card needs its essay");
        var first = essay.Reviews[0];
        var latest = essay.Reviews[^1];
        var compare = essay.Reviews.Count > 1;
        var hide = input.Visibility.HideExactNumbers;

        return new ShareCardSnapshot
        {
            Template = Template,
            CreatedAt = input.CreatedAt,
            DisplayName = input.DisplayName,
            ReferralCode = input.ReferralCode,
            HideExactNumbers = hide,
            Materials = [],
            Essay = new CardEssay
            {
                Language = essay.Language,
                Format = essay.Format,
                Drafts = essay.Drafts,
                LatestScore = input.Visibility.Percent(latest.Score),
                FirstScore = compare ? input.Visibility.Percent(first.Score) : null,
                LatestResult = hide ? null : latest.ExamResult,
                FirstResult = hide || !compare ? null : first.ExamResult,
                ReviewedAt = latest.ReviewedAt,
            },
        };
    }
}
