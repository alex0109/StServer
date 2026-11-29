using Application.DTOs.MaterialHistory;
using Domain.Utility.Share;

namespace Application.ShareCards.Templates;

// The material part of a card, shared by templates: only what the author turned on
internal static class CardMetrics
{
    public static CardMaterial Material(CardSource source, HistoryVisibility visibility, bool withThen)
    {
        var history = source.History;
        var summary = history.Summary;
        var metrics = new List<CardMetric>();

        void Add(HistoryMetric key, Func<MetricValue> now, Func<MetricValue?>? then = null)
        {
            if (visibility.Shows(key)) metrics.Add(new CardMetric(key, now(), withThen ? then?.Invoke() : null));
        }

        Add(HistoryMetric.TimeSpent, () => visibility.Duration(summary.ActiveSeconds));
        Add(HistoryMetric.Sessions, () => visibility.Count(summary.Sessions));
        Add(HistoryMetric.ActiveDays, () => visibility.Count(summary.ActiveDays));
        Add(HistoryMetric.Streak, () => visibility.Count(summary.LongestStreakDays));
        Add(HistoryMetric.WordsLearned, () => visibility.Count(summary.WordsLearned));
        Add(HistoryMetric.WordsAdded, () => visibility.Count(summary.WordsAdded));
        Add(HistoryMetric.Answers, () => visibility.Count(summary.QuestionsAnswered + summary.CardsReviewed));
        Add(HistoryMetric.Mastery, () => visibility.Percent(summary.MasteryPercent),
            () => source.FirstDay is { } first ? visibility.Percent(first.MasteryPercent) : null);

        // Only with a checked essay; "then" is the first essay, "now" the latest one
        if (history.Essays.First is { } firstEssay)
        {
            Add(HistoryMetric.EssayScore, () => visibility.Count((history.Essays.Latest ?? firstEssay).Score),
                () => history.Essays.Latest is null ? null : visibility.Count(firstEssay.Score));
        }

        return new CardMaterial
        {
            Title = visibility.Shows(HistoryMetric.MaterialTitle) ? source.Title : null,
            Wreath = visibility.Shows(HistoryMetric.Wreath) ? history.Wreath : null,
            Since = withThen ? summary.FirstStudiedOn : null,
            Metrics = metrics,
        };
    }
}
