using Application.DTOs.Onboarding;
using Application.Interfaces;
using Domain.Entities;
using Domain.Utility.Library;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Repositories;

public class OnboardingRepository : IOnboardingRepository
{
    private readonly AppDbContext _db;

    public OnboardingRepository(AppDbContext db)
    {
        _db = db;
    }

    public Task<OnboardingProfile?> GetAsync(Guid userId) =>
        _db.OnboardingProfiles.FirstOrDefaultAsync(x => x.UserId == userId);

    public async Task AddAsync(OnboardingProfile profile) => await _db.OnboardingProfiles.AddAsync(profile);

    public Task<bool> HasMaterialsAsync(Guid userId) =>
        _db.Materials.AnyAsync(x => x.UserId == userId && x.DeletedAt == null);

    public Task<bool> MaterialExistsAsync(Guid materialId, Guid userId) =>
        _db.Materials.AnyAsync(x => x.Id == materialId && x.UserId == userId && x.DeletedAt == null);

    public Task<List<LibraryItem>> GetLibraryItemsAsync(string language, int take) =>
        _db.LibraryItems.AsNoTracking()
            .Where(x => x.Status == LibraryItemStatus.Published && x.Language == language)
            .OrderByDescending(x => x.ImportsCount)
            .ThenBy(x => x.Id)
            .Take(take)
            .ToListAsync();

    public async Task<OnboardingStatsDto> GetStatsAsync()
    {
        var rows = _db.OnboardingProfiles.AsNoTracking();

        static List<OnboardingCountDto> Counts(IEnumerable<(string? Key, int Count)> groups) =>
            groups.Select(x => new OnboardingCountDto { Key = x.Key ?? "none", Count = x.Count })
                .OrderByDescending(x => x.Count)
                .ThenBy(x => x.Key, StringComparer.Ordinal)
                .ToList();

        var subjects = await rows.GroupBy(x => x.Subject).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        var languages = await rows.GroupBy(x => x.TargetLanguage).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        var goals = await rows.GroupBy(x => x.Goal).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        var levels = await rows.GroupBy(x => x.Level).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();
        var exams = await rows.GroupBy(x => x.ExamFormat).Select(g => new { g.Key, Count = g.Count() }).ToListAsync();

        return new OnboardingStatsDto
        {
            Started = await rows.CountAsync(),
            Completed = await rows.CountAsync(x => x.CompletedAt != null),
            Skipped = await rows.CountAsync(x => x.SkippedAt != null),
            CardsDismissed = await rows.CountAsync(x => x.CardDismissedAt != null),
            BySubject = Counts(subjects.Select(x => (x.Key?.ToString(), x.Count))),
            ByLanguage = Counts(languages.Select(x => (x.Key, x.Count))),
            ByGoal = Counts(goals.Select(x => (x.Key?.ToString(), x.Count))),
            ByLevel = Counts(levels.Select(x => (x.Key, x.Count))),
            ByExam = Counts(exams.Select(x => (x.Key, x.Count))),
        };
    }

    public Task SaveChangesAsync() => _db.SaveChangesAsync();
}
