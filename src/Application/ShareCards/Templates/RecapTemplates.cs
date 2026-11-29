using Application.DTOs.MaterialHistory;
using Application.MaterialHistory;
using Domain.Utility.Share;

namespace Application.ShareCards.Templates;

// A calendar month or year of study on the chosen materials: time, sessions, days, words, the word answered
// most and the hardest one, and a leaf for every milestone reached in it. Only what the author turned on
public abstract class RecapTemplate : IShareCardTemplate
{
    public abstract ShareCardTemplate Template { get; }
    public abstract RecapKind? Period { get; }
    public int MinMaterials => 1;
    public int MaxMaterials => 20;
    public bool NeedsMilestone => false;

    public ShareCardSnapshot Build(CardInput input)
    {
        var recap = input.Recap ?? throw new InvalidOperationException("A recap card needs its recap");
        var facts = recap.Recap.Facts;
        var visibility = input.Visibility;
        var metrics = new List<CardMetric>();

        void Add(HistoryMetric key, MetricValue value)
        {
            if (visibility.Shows(key)) metrics.Add(new CardMetric(key, value));
        }

        Add(HistoryMetric.TimeSpent, visibility.Duration(facts.ActiveSeconds));
        Add(HistoryMetric.Sessions, visibility.Count(facts.Sessions));
        Add(HistoryMetric.ActiveDays, visibility.Count(facts.ActiveDays));
        Add(HistoryMetric.Streak, visibility.Count(facts.LongestStreakDays));
        Add(HistoryMetric.WordsLearned, visibility.Count(facts.WordsLearned));
        Add(HistoryMetric.WordsAdded, visibility.Count(facts.WordsAdded));
        Add(HistoryMetric.Answers, visibility.Count(facts.Answers));

        CardWord? Word(HistoryMetric key, RecapWord? word, bool withMisses) =>
            visibility.Shows(key) && word is not null && recap.Recap.Words.TryGetValue(word.EntryId, out var entry)
                ? new CardWord(entry.Term, visibility.Count(word.Answers), withMisses ? visibility.Count(word.Misses) : null)
                : null;

        return new ShareCardSnapshot
        {
            Template = Template,
            CreatedAt = input.CreatedAt,
            DisplayName = input.DisplayName,
            ReferralCode = input.ReferralCode,
            HideExactNumbers = visibility.HideExactNumbers,
            Materials = visibility.Shows(HistoryMetric.MaterialTitle)
                ? recap.Titles.Select(title => new CardMaterial { Title = title, Metrics = [] }).ToList()
                : [],
            Recap = new CardRecap
            {
                Kind = facts.Period.Kind,
                Period = facts.Period.Code,
                Wreath = visibility.Shows(HistoryMetric.Wreath)
                    ? new WreathDto
                    {
                        Leaves = Math.Min(facts.MilestonesReached, Wreath.MaxLeaves),
                        MaxLeaves = Wreath.MaxLeaves,
                        IsClosed = false,
                        HasGoldLeaf = false,
                    }
                    : null,
                Metrics = metrics,
                MostReviewedWord = Word(HistoryMetric.MostReviewedWord, facts.MostReviewedWord, withMisses: false),
                HardestWord = Word(HistoryMetric.HardestWord, facts.HardestWord, withMisses: true),
            },
        };
    }
}

public sealed class MonthlyRecapTemplate : RecapTemplate
{
    public override ShareCardTemplate Template => ShareCardTemplate.MonthlyRecap;
    public override RecapKind? Period => RecapKind.Month;
}

// "2026 in Studytracker": the same recap over a whole year
public sealed class YearRecapTemplate : RecapTemplate
{
    public override ShareCardTemplate Template => ShareCardTemplate.YearRecap;
    public override RecapKind? Period => RecapKind.Year;
}
