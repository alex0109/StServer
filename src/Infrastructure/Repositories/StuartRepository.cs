using Application.Interfaces;
using Domain.Entities;
using Domain.Utility.Notification;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Repositories;

public class StuartRepository : IStuartRepository
{
    private readonly AppDbContext _db;

    public StuartRepository(AppDbContext db)
    {
        _db = db;
    }

    public Task<StuartUserState?> GetStateAsync(Guid userId) =>
        _db.StuartUserStates.AsNoTracking().FirstOrDefaultAsync(x => x.UserId == userId);

    public async Task SaveStateAsync(StuartUserState state)
    {
        var exists = await _db.StuartUserStates.AnyAsync(x => x.UserId == state.UserId);
        if (exists) _db.StuartUserStates.Update(state);
        else _db.StuartUserStates.Add(state);
        await _db.SaveChangesAsync();
        _db.Entry(state).State = EntityState.Detached;
    }

    public async Task AddEventsAsync(IReadOnlyCollection<StuartSecurityEvent> events)
    {
        if (events.Count == 0) return;
        _db.StuartSecurityEvents.AddRange(events);
        await _db.SaveChangesAsync();
        foreach (var item in events) _db.Entry(item).State = EntityState.Detached;
    }

    public Task<int> CountClosuresSinceAsync(Guid userId, DateTime since) =>
        _db.StuartSecurityEvents.CountAsync(x => x.UserId == userId && x.ClosedConversation && x.CreatedAt >= since);

    public async Task<List<StuartMaterialRow>> GetMaterialsAsync(Guid userId, int take, int dictionariesPerMaterial)
    {
        var rows = await _db.Materials
            .AsNoTracking()
            .Where(m => m.UserId == userId && m.DeletedAt == null)
            .Select(m => new
            {
                m.Id,
                m.Title,
                m.Type,
                m.CreatedAt,
                LastStudied = _db.MaterialDailyStats
                    .Where(s => s.MaterialId == m.Id && s.UserId == userId)
                    .Max(s => (DateOnly?)s.LocalDate),
                Dictionaries = m.Dictionaries
                    .OrderBy(d => d.CreatedAt)
                    .Take(dictionariesPerMaterial)
                    .Select(d => new { d.Id, d.Title, Words = d.Entries.Count })
                    .ToList(),
            })
            .OrderByDescending(x => x.LastStudied.HasValue)
            .ThenByDescending(x => x.LastStudied)
            .ThenByDescending(x => x.CreatedAt)
            .Take(take)
            .ToListAsync();

        return rows
            .Select(x => new StuartMaterialRow(
                x.Id,
                x.Title,
                x.Type.ToString(),
                x.LastStudied,
                x.Dictionaries.Select(d => new StuartDictionaryRow(d.Id, d.Title, d.Words)).ToList()))
            .ToList();
    }

    public async Task<StuartMaterialText?> GetMaterialTextAsync(Guid userId, Guid materialId)
    {
        var material = await _db.Materials
            .AsNoTracking()
            .Where(m => m.Id == materialId && m.UserId == userId && m.DeletedAt == null)
            .Select(m => new { m.Id, m.Title, m.Content })
            .FirstOrDefaultAsync();
        if (material is null) return null;

        var notes = await _db.Notes
            .AsNoTracking()
            .Where(n => n.MaterialId == materialId && n.UserId == userId)
            .OrderBy(n => n.Order)
            .Select(n => new StuartNoteText(n.Title, n.TextContent))
            .ToListAsync();

        return new StuartMaterialText(material.Id, material.Title, material.Content, notes);
    }

    public Task<bool> MaterialExistsAsync(Guid materialId) =>
        _db.Materials.AnyAsync(m => m.Id == materialId);

    public Task<bool> DictionaryExistsAsync(Guid dictionaryId) =>
        _db.Dictionaries.AnyAsync(d => d.Id == dictionaryId);

    public Task<bool> ReminderSentSinceAsync(Guid userId, DateTime since) =>
        _db.UserNotifications.AnyAsync(n =>
            n.UserId == userId
            && (n.Type == NotificationType.DailyReview || n.Type == NotificationType.StreakAtRisk)
            && (n.EmailSentAt >= since || n.TelegramSentAt >= since));

    public async Task<List<StuartFlaggedRow>> ListFlaggedAsync(DateTime now, DateTime eventsSince, int take)
    {
        var states = await _db.StuartUserStates
            .AsNoTracking()
            .Where(s => s.FlaggedAt != null || s.BlockedUntil > now)
            .OrderByDescending(s => s.FlaggedAt ?? s.UpdatedAt)
            .Take(take)
            .ToListAsync();
        var userIds = states.Select(s => s.UserId).ToList();

        var events = await _db.StuartSecurityEvents
            .AsNoTracking()
            .Where(e => userIds.Contains(e.UserId) && e.CreatedAt >= eventsSince)
            .GroupBy(e => new { e.UserId, e.Category })
            .Select(g => new { g.Key.UserId, g.Key.Category, Count = g.Count(), Closures = g.Count(e => e.ClosedConversation) })
            .ToListAsync();

        return states.Select(s =>
        {
            var mine = events.Where(e => e.UserId == s.UserId).ToList();
            return new StuartFlaggedRow(s.UserId, s.FlaggedAt, s.BlockedUntil, s.CooldownUntil, mine.Sum(e => e.Closures),
                mine.ToDictionary(e => e.Category, e => e.Count));
        }).ToList();
    }

    public Task<int> DeleteEventsBeforeAsync(DateTime cutoff) =>
        _db.StuartSecurityEvents.Where(e => e.CreatedAt < cutoff).ExecuteDeleteAsync();

    public Task<int> ClearFlagsBeforeAsync(DateTime cutoff, DateTime now) =>
        _db.StuartUserStates
            .Where(s => s.FlaggedAt < cutoff && (s.BlockedUntil == null || s.BlockedUntil <= now))
            .ExecuteUpdateAsync(x => x.SetProperty(s => s.FlaggedAt, (DateTime?)null));
}
