using Application.DTOs.Stuart;
using Application.Interfaces;
using Domain.Utility.Admin;

namespace Application.Stuart;

public interface IStuartAdminService
{
    Task<List<StuartFlaggedUserDto>> ListFlaggedAsync(int take, CancellationToken cancellationToken = default);

    // Lifts the block, the cooldown and the flag. False when the account has nothing to lift
    Task<bool> UnblockAsync(Guid userId);
}

// The owner's view of Stuart's abuse limits: flagged accounts, and lifting a block that shouldn't have happened
public class StuartAdminService : IStuartAdminService
{
    private readonly IStuartRepository _repository;
    private readonly IAuthUserAdmin _auth;
    private readonly IAdminAudit _audit;
    private readonly StuartOptions _options;
    private readonly TimeProvider _time;

    public StuartAdminService(IStuartRepository repository, IAuthUserAdmin auth, IAdminAudit audit, StuartOptions options, TimeProvider time)
    {
        _repository = repository;
        _auth = auth;
        _audit = audit;
        _options = options;
        _time = time;
    }

    public async Task<List<StuartFlaggedUserDto>> ListFlaggedAsync(int take, CancellationToken cancellationToken = default)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var rows = await _repository.ListFlaggedAsync(now, now.AddDays(-_options.SecurityEventDays), take);
        var emails = await _auth.GetEmailsAsync(rows.Select(x => x.UserId).ToList(), cancellationToken);

        return rows.Select(x => new StuartFlaggedUserDto(
            x.UserId, emails.GetValueOrDefault(x.UserId), x.FlaggedAt, x.BlockedUntil > now ? x.BlockedUntil : null,
            x.CooldownUntil > now ? x.CooldownUntil : null, x.Closures, x.Categories)).ToList();
    }

    public async Task<bool> UnblockAsync(Guid userId)
    {
        var state = await _repository.GetStateAsync(userId);
        if (state is null || state is { FlaggedAt: null, BlockedUntil: null, CooldownUntil: null }) return false;

        state.BlockedUntil = null;
        state.CooldownUntil = null;
        state.FlaggedAt = null;
        state.UpdatedAt = _time.GetUtcNow().UtcDateTime;
        await _repository.SaveStateAsync(state);

        await _audit.RecordAsync(AdminAction.UnblockStuart, userId);
        return true;
    }
}
