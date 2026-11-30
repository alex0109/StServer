using Application.Interfaces;
using Domain.Entities;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Repositories;

public class EssayPromptRepository : IEssayPromptRepository
{
    private readonly AppDbContext _db;

    public EssayPromptRepository(AppDbContext db)
    {
        _db = db;
    }

    public Task<List<EssayPrompt>> ListActiveAsync(string language, string? level)
    {
        var query = _db.EssayPrompts.AsNoTracking().Where(x => x.IsActive && x.Language == language);
        if (level is not null) query = query.Where(x => x.Level == level);

        return query
            .OrderBy(x => x.Format == null ? 0 : 1).ThenBy(x => x.Format).ThenBy(x => x.Level).ThenBy(x => x.SeedKey).ThenBy(x => x.Title)
            .ToListAsync();
    }

    public Task<List<EssayPrompt>> ListAllAsync(string? language)
    {
        var query = _db.EssayPrompts.AsNoTracking();
        if (language is not null) query = query.Where(x => x.Language == language);

        return query
            .OrderBy(x => x.Language).ThenBy(x => x.Format == null ? 0 : 1).ThenBy(x => x.Format).ThenBy(x => x.Level)
            .ThenBy(x => x.SeedKey).ThenBy(x => x.Title)
            .ToListAsync();
    }

    public Task<EssayPrompt?> GetAsync(Guid id) => _db.EssayPrompts.FirstOrDefaultAsync(x => x.Id == id);

    public async Task<HashSet<string>> GetSeedKeysAsync() =>
        (await _db.EssayPrompts.AsNoTracking().Where(x => x.SeedKey != null).Select(x => x.SeedKey!).ToListAsync()).ToHashSet();

    public async Task AddAsync(EssayPrompt prompt) => await _db.EssayPrompts.AddAsync(prompt);

    public void Remove(EssayPrompt prompt) => _db.EssayPrompts.Remove(prompt);

    public Task SaveChangesAsync() => _db.SaveChangesAsync();
}
