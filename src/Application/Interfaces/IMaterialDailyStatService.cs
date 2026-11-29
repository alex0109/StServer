using Application.MaterialHistory;

namespace Application.Interfaces;

public interface IMaterialDailyStatService
{
    // Days of a material computed from the log now: the job stores them, "today" is shown straight from here
    Task<List<MaterialDay>> ComputeAsync(Guid userId, Guid materialId, IReadOnlyCollection<DateOnly> dates);

    Task<MaterialDay> TodayAsync(Guid userId, Guid materialId);

    // Rebuilds every day touched since the moment; with recentDays also the day rows rebuilt since then.
    // Returns how many days were written and which materials they were of
    Task<RebuiltDays> RebuildTouchedAsync(DateTime since, bool recentDays = false);
}

public sealed record RebuiltDays(int Days, IReadOnlyList<(Guid UserId, Guid MaterialId)> Materials);
