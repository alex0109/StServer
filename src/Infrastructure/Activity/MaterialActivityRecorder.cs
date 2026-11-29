using Application.Interfaces;
using Domain.Entities;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Activity;

// Scoped like the DbContext: events wait in its change tracker and go out with the service's own save
public class MaterialActivityRecorder : IMaterialActivityRecorder
{
    private readonly AppDbContext _db;

    public MaterialActivityRecorder(AppDbContext db)
    {
        _db = db;
    }

    public void Record(MaterialActivityEvent activity)
    {
        // The same action recorded twice in one request is still one event
        var pending = _db.ChangeTracker.Entries<MaterialActivityEvent>()
            .Any(x => x.State != EntityState.Deleted && x.Entity.DedupeKey == activity.DedupeKey);
        if (pending) return;

        _db.MaterialActivityEvents.Add(activity);
    }

    public async Task ForgetAsync(string dedupeKey)
    {
        var activity = await _db.MaterialActivityEvents.FirstOrDefaultAsync(x => x.DedupeKey == dedupeKey);
        if (activity is not null) _db.MaterialActivityEvents.Remove(activity);
    }
}
