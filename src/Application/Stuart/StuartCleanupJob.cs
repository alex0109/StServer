using Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace Application.Stuart;

// Security events are kept 90 days, then go; so do flags that old on accounts no longer blocked
public class StuartCleanupJob
{
    private readonly IStuartRepository _repository;
    private readonly StuartOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger<StuartCleanupJob> _logger;

    public StuartCleanupJob(IStuartRepository repository, StuartOptions options, TimeProvider time, ILogger<StuartCleanupJob> logger)
    {
        _repository = repository;
        _options = options;
        _time = time;
        _logger = logger;
    }

    public async Task Cleanup()
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var cutoff = now.AddDays(-_options.SecurityEventDays);
        var events = await _repository.DeleteEventsBeforeAsync(cutoff);
        var flags = await _repository.ClearFlagsBeforeAsync(cutoff, now);
        _logger.LogInformation("Removed {Events} old Stuart security events and {Flags} old flags", events, flags);
    }
}
