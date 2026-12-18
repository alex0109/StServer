using System.Collections.Concurrent;

namespace Application.Stuart;

// At most one reply of a user is generated at a time. One instance of the API runs, so memory is enough
public sealed class StuartInFlight
{
    private readonly ConcurrentDictionary<Guid, byte> _users = new();

    public bool TryEnter(Guid userId) => _users.TryAdd(userId, 0);

    public void Leave(Guid userId) => _users.TryRemove(userId, out _);
}
