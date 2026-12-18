using Application.Interfaces;
using Application.Stuart;
using Microsoft.Extensions.Caching.Memory;

namespace Infrastructure.Caching;

// Conversations live in process memory only: one instance of the API runs. Scaling out needs a shared cache
public sealed class StuartConversationStore : IStuartConversationStore
{
    private readonly IMemoryCache _cache;
    private readonly TimeSpan _lifetime;

    public StuartConversationStore(IMemoryCache cache, StuartOptions options)
    {
        _cache = cache;
        _lifetime = TimeSpan.FromMinutes(options.ConversationMinutes);
    }

    private static string ConversationKey(Guid userId) => $"stuart:conversation:{userId}";
    private static string OwnerKey(Guid conversationId) => $"stuart:owner:{conversationId}";

    public void Save(StuartConversation conversation)
    {
        Remove(conversation.UserId);
        var options = new MemoryCacheEntryOptions { SlidingExpiration = _lifetime };
        _cache.Set(ConversationKey(conversation.UserId), conversation, options);
        _cache.Set(OwnerKey(conversation.Id), conversation.UserId, options);
    }

    public StuartConversation? Get(Guid userId, Guid conversationId)
    {
        if (!_cache.TryGetValue(ConversationKey(userId), out StuartConversation? conversation)
            || conversation is null
            || conversation.Id != conversationId)
            return null;

        // Keeps the owner entry alive as long as the conversation
        _cache.TryGetValue(OwnerKey(conversationId), out _);
        return conversation;
    }

    public Guid? OwnerOf(Guid conversationId) =>
        _cache.TryGetValue(OwnerKey(conversationId), out Guid owner) ? owner : null;

    public void Remove(Guid userId)
    {
        if (_cache.TryGetValue(ConversationKey(userId), out StuartConversation? old) && old is not null)
            _cache.Remove(OwnerKey(old.Id));
        _cache.Remove(ConversationKey(userId));
    }
}
