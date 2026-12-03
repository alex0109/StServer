using Application.Interfaces;
using Domain.Entities;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Infrastructure.Repositories;

public class WordExerciseRepository : IWordExerciseRepository
{
    private readonly AppDbContext _db;

    public WordExerciseRepository(AppDbContext db)
    {
        _db = db;
    }

    public Task<WordExerciseAttempt?> GetAsync(Guid attemptId, Guid userId) =>
        _db.WordExerciseAttempts.FirstOrDefaultAsync(x => x.Id == attemptId && x.UserId == userId);

    // The id is the client's: two requests at once can't both insert it, the second learns it is taken
    public async Task<bool> TryAddAsync(WordExerciseAttempt attempt)
    {
        _db.WordExerciseAttempts.Add(attempt);
        try
        {
            await _db.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            _db.Entry(attempt).State = EntityState.Detached;
            return false;
        }
    }

    public Task SaveChangesAsync() => _db.SaveChangesAsync();
}
