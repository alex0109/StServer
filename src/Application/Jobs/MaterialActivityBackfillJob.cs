using Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace Application.Jobs;

// Rebuilds the activity log from what was stored before it existed: answers, reviews, words, notes,
// essay checks and finished materials, with their own times. Runs on every start; keys make a second
// run add nothing, so it also picks up rows written by an old instance during a deploy
public class MaterialActivityBackfillJob
{
    public const int BatchSize = 2000;

    private readonly IMaterialActivityRepository _repo;
    private readonly ILogger<MaterialActivityBackfillJob> _logger;

    public MaterialActivityBackfillJob(IMaterialActivityRepository repo, ILogger<MaterialActivityBackfillJob> logger)
    {
        _repo = repo;
        _logger = logger;
    }

    public async Task<int> Run()
    {
        var total = 0;

        foreach (var source in Enum.GetValues<MaterialActivitySource>())
        {
            var added = 0;
            Guid? after = null;

            // Rows in id order, so every batch starts where the last one ended
            while (true)
            {
                var batch = await _repo.BackfillAsync(source, after, BatchSize);
                added += batch.Added;

                if (batch.LastId is null) break;
                after = batch.LastId;
            }

            if (added > 0)
                _logger.LogInformation("Activity log: {Added} events rebuilt from {Source}", added, source);

            total += added;
        }

        return total;
    }
}
