using Domain.Utility.Share;

namespace Application.ShareCards;

// A number on a card: the exact value, or only the step it reached ("100+") when exact numbers are hidden
public sealed record MetricValue(double? Value, double? AtLeast);

// Which parts of a history someone else may see, and whether exact numbers are shown. Its own concept,
// kept apart from share cards, so a future study group can show a material through the same rules
public sealed record HistoryVisibility(IReadOnlySet<HistoryMetric> Metrics, bool HideExactNumbers)
{
    private static readonly int[] CountSteps = [0, 1, 5, 10, 25, 50, 100, 250, 500, 1000, 2500, 5000, 10000];
    private static readonly int[] HourSteps = [0, 1, 2, 5, 10, 25, 50, 100, 250, 500, 1000];

    public bool Shows(HistoryMetric metric) => Metrics.Contains(metric);

    public MetricValue Count(double value) =>
        HideExactNumbers ? new MetricValue(null, Floor(CountSteps, value)) : new MetricValue(value, null);

    // Seconds shown as hours steps when hidden
    public MetricValue Duration(double seconds) =>
        HideExactNumbers ? new MetricValue(null, Floor(HourSteps, seconds / 3600) * 3600) : new MetricValue(seconds, null);

    // Percent shown as tens when hidden
    public MetricValue Percent(double percent) =>
        HideExactNumbers ? new MetricValue(null, Math.Floor(percent / 10) * 10) : new MetricValue(Math.Round(percent, 1), null);

    private static double Floor(int[] steps, double value) => steps.Where(step => step <= value).DefaultIfEmpty(0).Max();
}
