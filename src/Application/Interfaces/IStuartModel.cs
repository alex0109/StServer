using Application.Stuart;

namespace Application.Interfaces;

// The chat model behind Stuart. Streams one model call; tool calls are run by the caller.
// Throws AiProviderException when the provider can't answer
public interface IStuartModel
{
    bool IsConfigured { get; }

    IAsyncEnumerable<StuartModelEvent> StreamAsync(StuartModelRequest request, CancellationToken cancellationToken);
}
