using Application.DTOs.Stuart;
using Application.Stuart;

namespace Application.Interfaces;

public interface IStuartChatService
{
    Task<StuartStateDto> GetStateAsync();

    // A new conversation replaces the user's previous one
    Task<StuartConversationDto> StartAsync(StuartStartDto dto);

    // "New conversation" and leaving the page: the history is gone
    void End(Guid conversationId);

    // Everything that can fail with a status code, checked before the response starts streaming
    Task<StuartReply> BeginReplyAsync(Guid conversationId, StuartMessageDto dto);

    // Streams the reply; never throws, failures become an error event
    Task RunReplyAsync(StuartReply reply, IStuartEventSink sink, CancellationToken cancellationToken);

    // A word card the user confirmed, into a dictionary of theirs
    Task<StuartWordAddedDto> AddWordAsync(Guid conversationId, Guid proposalId, StuartAddWordDto dto);
}
