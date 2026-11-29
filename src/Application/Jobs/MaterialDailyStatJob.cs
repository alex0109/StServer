using Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace Application.Jobs;

// Keeps the daily stats of materials up to date, then awards the milestones of the materials it touched.
// Every run rebuilds whole days from the log and replaces their rows, and a milestone is awarded once,
// so runs may overlap or repeat: the result is the same. The first runs after the log was rebuilt from
// history award the milestones of that history, marked as backfilled
public class MaterialDailyStatJob
{
    // Runs every 15 minutes and looks a little further back, so a late or failed run loses nothing
    public static readonly TimeSpan Lookback = TimeSpan.FromMinutes(45);
    // The nightly run covers a longer stop of the server, and days where an answer was undone
    public static readonly TimeSpan NightlyLookback = TimeSpan.FromDays(3);

    private readonly IMaterialDailyStatService _stats;
    private readonly IMilestoneEvaluator _milestones;
    private readonly TimeProvider _time;
    private readonly ILogger<MaterialDailyStatJob> _logger;

    public MaterialDailyStatJob(
        IMaterialDailyStatService stats,
        IMilestoneEvaluator milestones,
        TimeProvider time,
        ILogger<MaterialDailyStatJob> logger)
    {
        _stats = stats;
        _milestones = milestones;
        _time = time;
        _logger = logger;
    }

    public Task<int> Run() => RebuildAsync(Lookback, recentDays: false);

    public Task<int> RunNightly() => RebuildAsync(NightlyLookback, recentDays: true);

    private async Task<int> RebuildAsync(TimeSpan lookback, bool recentDays)
    {
        var rebuilt = await _stats.RebuildTouchedAsync(_time.GetUtcNow().UtcDateTime - lookback, recentDays);

        var awarded = 0;
        foreach (var (userId, materialId) in rebuilt.Materials)
            awarded += (await _milestones.EvaluateAsync(userId, materialId)).Count;

        if (rebuilt.Days > 0 || awarded > 0)
            _logger.LogInformation("Material history: {Days} days rebuilt, {Milestones} milestones awarded", rebuilt.Days, awarded);

        return rebuilt.Days;
    }
}
