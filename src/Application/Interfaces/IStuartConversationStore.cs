using Application.Stuart;

namespace Application.Interfaces;

// Stuart's conversations in memory, with a sliding lifetime. One per user
public interface IStuartConversationStore
{
    // Replaces the user's previous conversation
    void Save(StuartConversation conversation);

    // Null when it expired, was closed or belongs to someone else
    StuartConversation? Get(Guid userId, Guid conversationId);

    // Whose live conversation this id is, to notice one used by another account
    Guid? OwnerOf(Guid conversationId);

    void Remove(Guid userId);
}
