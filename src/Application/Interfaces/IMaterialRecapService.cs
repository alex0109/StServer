using Application.MaterialHistory;
using Domain.Entities;

namespace Application.Interfaces;

// A recap with the words it names, ready for a card
public sealed record MaterialRecap(RecapFacts Facts, IReadOnlyDictionary<Guid, DictionaryEntry> Words);

public interface IMaterialRecapService
{
    // Materials must already be checked as the user's own
    Task<MaterialRecap> BuildAsync(Guid userId, IReadOnlyList<Guid> materialIds, RecapPeriod period);

    // The user's today, to keep recaps out of the future
    Task<DateOnly> TodayAsync(Guid userId);
}
