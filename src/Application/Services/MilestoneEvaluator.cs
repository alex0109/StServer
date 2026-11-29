using Application.Interfaces;
using Application.MaterialHistory;
using Application.MaterialHistory.Milestones;
using Domain.Entities;

namespace Application.Services;

// Builds the material's context once, asks every rule, and awards each step once. Knows no rule by name
public class MilestoneEvaluator : IMilestoneEvaluator
{
    private readonly IEnumerable<IMilestoneRule> _rules;
    private readonly IMaterialHistoryRepository _history;
    private readonly IMilestoneRepository _milestones;
    private readonly IUserTimeZoneProvider _timeZones;
    private readonly TimeProvider _time;

    public MilestoneEvaluator(
        IEnumerable<IMilestoneRule> rules,
        IMaterialHistoryRepository history,
        IMilestoneRepository milestones,
        IUserTimeZoneProvider timeZones,
        TimeProvider time)
    {
        _rules = rules;
        _history = history;
        _milestones = milestones;
        _timeZones = timeZones;
        _time = time;
    }

    public async Task<List<MaterialMilestone>> EvaluateAsync(Guid userId, Guid materialId)
    {
        var events = await _history.GetMaterialActivityAsync(userId, materialId);
        if (events.Count == 0) return [];

        var now = _time.GetUtcNow().UtcDateTime;
        var context = MilestoneContext.Build(
            materialId,
            await _timeZones.GetAsync(userId),
            now,
            events.Select(MaterialActivities.ToPoint),
            await _history.GetMasteryItemsAsync(materialId),
            await _history.GetItemReviewsAsync(materialId));

        var awarded = (await _milestones.GetAsync(userId, materialId)).Select(x => (x.Type, x.Threshold)).ToHashSet();
        var liveSince = await _milestones.GetLiveSinceAsync(userId);
        var added = new List<MaterialMilestone>();

        foreach (var award in _rules.SelectMany(rule => rule.Evaluate(context)).OrderBy(x => x.AchievedAt))
        {
            if (!awarded.Add((award.Type, award.Threshold))) continue;

            var milestone = new MaterialMilestone
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                MaterialId = materialId,
                Type = award.Type,
                Threshold = award.Threshold,
                AchievedAt = award.AchievedAt,
                // Reached before the user's activity was recorded live: history, not news
                IsBackfilled = liveSince is null || award.AchievedAt < liveSince,
                CreatedAt = now,
            };

            if (await _milestones.TryAddAsync(milestone)) added.Add(milestone);
        }

        return added;
    }
}
