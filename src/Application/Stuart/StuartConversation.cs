namespace Application.Stuart;

// One conversation, only in memory and never in the database. A user has at most one: a new conversation
// replaces the old one. Destroyed after inactivity, on "New conversation" and when closed for abuse.
// Only one reply of a user runs at a time, so nothing here is shared between threads
public sealed class StuartConversation
{
    private readonly List<StuartTurn> _turns = [];

    public required Guid Id { get; init; }
    public required Guid UserId { get; init; }
    public required DateTime CreatedAt { get; init; }

    // Random per conversation: if the model ever writes it, the system prompt is leaking
    public required string Canary { get; init; }

    // The part of the system prompt made for this user: language, crisis lines, canary and study context
    public required string SessionSystem { get; init; }

    public IReadOnlyList<StuartTurn> Turns => _turns;
    public int UserTurns { get; private set; }
    public int Strikes { get; set; }

    // Set once a message looked like a crisis: such a conversation is never closed
    public bool Crisis { get; set; }

    // The material whose text the model already has
    public Guid? MaterialId { get; set; }

    // Word cards shown in this conversation, by id
    public Dictionary<Guid, StuartWordProposal> Proposals { get; } = [];

    // A finished exchange: the user's message, the model's turns and tool results. A failed reply is never
    // appended, so the history the model sees only grows and never changes
    public void Append(IReadOnlyList<StuartTurn> exchange)
    {
        foreach (var turn in exchange)
        {
            // Tool results that ended the previous reply and the next message are one user turn
            if (_turns.Count > 0 && _turns[^1].Role == turn.Role)
                _turns[^1] = _turns[^1] with { Blocks = [.. _turns[^1].Blocks, .. turn.Blocks] };
            else
                _turns.Add(turn);
        }

        UserTurns++;
    }
}

public sealed class StuartWordProposal
{
    public required Guid Id { get; init; }
    public required string Word { get; init; }
    public required string Translation { get; init; }
    public bool Added { get; set; }
}
