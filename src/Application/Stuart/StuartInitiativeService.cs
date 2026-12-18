using Application.DTOs.Stuart;
using Application.Interfaces;
using Application.Services.Ai;
using Application.Statistics;
using Domain.Entities;
using Domain.Utility.Ai;

namespace Application.Stuart;

public interface IStuartInitiativeService
{
    // Today's invitation, at most one a local day; null when Stuart should keep quiet. Taking it uses it up
    Task<StuartInitiativeDto?> ClaimAsync(StuartInitiativeRequestDto dto);

    // "Not now" twice in a row pauses the invitations; "yes" starts the count again
    Task AnswerAsync(bool accepted);

    Task SetInitiativesAsync(bool on);
}

// When Stuart may speak first. Only times and counts are kept, never what was said
public class StuartInitiativeService : IStuartInitiativeService
{
    private readonly IUserContext _user;
    private readonly IStuartRepository _repository;
    private readonly IUserProfileRepository _profiles;
    private readonly IReviewService _review;
    private readonly IAiUsageService _usage;
    private readonly IStuartModel _model;
    private readonly StuartOptions _options;
    private readonly TimeProvider _time;

    public StuartInitiativeService(
        IUserContext user,
        IStuartRepository repository,
        IUserProfileRepository profiles,
        IReviewService review,
        IAiUsageService usage,
        IStuartModel model,
        StuartOptions options,
        TimeProvider time)
    {
        _user = user;
        _repository = repository;
        _profiles = profiles;
        _review = review;
        _usage = usage;
        _model = model;
        _options = options;
        _time = time;
    }

    public async Task<StuartInitiativeDto?> ClaimAsync(StuartInitiativeRequestDto dto)
    {
        if (!_options.Enabled || !_options.InitiativesEnabled || !_model.IsConfigured) return null;
        // Guests have no chat to be invited to
        if (string.Equals(_user.Claim(AiService.AnonymousClaim), "true", StringComparison.OrdinalIgnoreCase)) return null;

        var userId = _user.UserId;
        var now = _time.GetUtcNow().UtcDateTime;
        var state = await _repository.GetStateAsync(userId);
        if (state is { InitiativesOff: true } || state?.InitiativesPausedUntil > now) return null;
        if (state?.BlockedUntil > now || state?.CooldownUntil > now) return null;

        // The profile's zone when the user set one, the browser's otherwise
        var profile = await _profiles.GetAsync(userId);
        var zone = UserTimeZone.TryResolve(profile?.TimeZone, out var own) ? own : UserTimeZone.Resolve(dto.TimeZone);
        var local = UserTimeZone.ToLocal(now, zone);
        if (local.Hour < _options.InitiativeFromHour || local.Hour >= _options.InitiativeToHour) return null;

        var today = DateOnly.FromDateTime(local);
        if (state?.LastInitiativeAt is { } last && UserTimeZone.LocalDate(last, zone) == today) return null;

        // A reminder already went out today: one nudge a day is enough
        var dayStart = UserTimeZone.EndOfLocalDayUtc(today.AddDays(-1), zone);
        if (await _repository.ReminderSentSinceAsync(userId, dayStart)) return null;

        // No replies left this month and no credits he may take: an invitation would only end at a paywall
        if (!await _usage.CanUseAsync(userId, AiFeature.StuartChat)) return null;

        var review = await _review.GetTodayAsync();
        var due = review.DueWords + review.DueQuestions;
        var material = review.Materials.Where(x => x.Due > 0).MaxBy(x => x.Due)?.Title;

        state ??= new StuartUserState { UserId = userId };
        state.LastInitiativeAt = now;
        state.UpdatedAt = now;
        await _repository.SaveStateAsync(state);

        return due > 0
            ? new StuartInitiativeDto { Opener = "due", Due = due, Material = material }
            : new StuartInitiativeDto { Opener = "hello" };
    }

    public async Task AnswerAsync(bool accepted)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        var state = await _repository.GetStateAsync(_user.UserId);
        // Only an invitation that was really made can be answered
        if (state?.LastInitiativeAt is not { } last || now - last > TimeSpan.FromDays(1)) return;

        if (accepted) state.InitiativeDismissals = 0;
        else if (++state.InitiativeDismissals >= _options.InitiativeDismissalsBeforePause)
        {
            state.InitiativeDismissals = 0;
            state.InitiativesPausedUntil = now.AddDays(_options.InitiativePauseDays);
        }

        state.UpdatedAt = now;
        await _repository.SaveStateAsync(state);
    }

    public async Task SetInitiativesAsync(bool on)
    {
        var userId = _user.UserId;
        var now = _time.GetUtcNow().UtcDateTime;
        var state = await _repository.GetStateAsync(userId) ?? new StuartUserState { UserId = userId };
        state.InitiativesOff = !on;
        // Switching them back on is a fresh start
        if (on)
        {
            state.InitiativeDismissals = 0;
            state.InitiativesPausedUntil = null;
        }

        state.UpdatedAt = now;
        await _repository.SaveStateAsync(state);
    }
}
