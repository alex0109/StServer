namespace Application.Stuart;

// Server-sent events of one reply: delta, word_card, warning, closed, replace, done, error
public interface IStuartEventSink
{
    Task SendAsync(string type, object data);
}
