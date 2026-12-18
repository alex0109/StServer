using Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace Application.Jobs;

// Guests' level tests nobody signed in to keep go after a week; tests left half-way, after a month
public class LevelTestCleanupJob
{
    private const int GuestDays = 7;
    private const int UnfinishedDays = 30;

    private readonly ILevelTestRepository _repo;
    private readonly TimeProvider _time;
    private readonly ILogger<LevelTestCleanupJob> _logger;

    public LevelTestCleanupJob(ILevelTestRepository repo, TimeProvider time, ILogger<LevelTestCleanupJob> logger)
    {
        _repo = repo;
        _time = time;
        _logger = logger;
    }

    public async Task Cleanup()
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var removed = await _repo.DeleteStaleAsync(now.AddDays(-GuestDays), now.AddDays(-UnfinishedDays));
        _logger.LogInformation("Removed {Count} old level test attempts", removed);
    }
}
