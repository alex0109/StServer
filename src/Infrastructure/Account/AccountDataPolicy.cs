using Domain.Entities;
using Domain.Utility.Material;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Account;

public enum AccountDataAction
{
    Delete,
    Anonymize,
    Keep,
}

// What a step does with the rows of one user; tombstone is a fresh id for anonymized rows of this deletion
public delegate Task<int> AccountDataStep(AppDbContext db, Guid userId, Guid tombstone);

public sealed record AccountDataRule(Type Entity, AccountDataAction Action, string Why, AccountDataStep? Step);

// What happens to every table on account deletion. A test walks the EF model, so a new table
// with a user id can't be forgotten here. Tables without one go by cascade from their parent
public static class AccountDataPolicy
{
    public const string DeletedAuthor = "Deleted user";

    public static string FeedbackSenderKey(Guid userId) => $"user:{userId}";

    // Content of the app itself, written by admins, with nothing of any user in it: no rule, nothing to delete
    // Telegram update ids are kept a few days only to skip repeated deliveries; they say nothing about anyone
    public static readonly IReadOnlySet<Type> SharedTables = new HashSet<Type> { typeof(EssayPrompt), typeof(TelegramUpdate) };

    // Children first: the cascades from materials then have little left to find
    public static readonly IReadOnlyList<AccountDataRule> Rules =
    [
        // Before the materials: a group on the user's own material ends with it, a library group goes on with
        // its longest-standing member; members' copies and progress stay theirs
        new(typeof(StudyGroup), AccountDataAction.Delete,
            "Groups the user owns: handed to the longest-standing member, or deleted when there is none or the material was theirs",
            async (db, userId, _) =>
            {
                var now = DateTime.UtcNow;
                var rows = 0;
                var owned = await db.StudyGroups.Include(x => x.Members).Where(x => x.OwnerUserId == userId).ToListAsync();
                foreach (var group in owned)
                {
                    var next = group.ArchivedAt is null && group.SourceType == SyncSourceType.Library
                        ? group.Members.Where(x => x.IsActive && x.UserId != userId).MinBy(x => x.JoinedAt)
                        : null;
                    if (next is not null) group.OwnerUserId = next.UserId;
                    else db.StudyGroups.Remove(group);
                    rows++;
                }
                await db.SaveChangesAsync();

                // Copies of the user's own materials stop following them: those materials go with the account
                return rows + await db.Materials
                    .Where(x => x.SyncSourceType == SyncSourceType.Material && x.LockedAt != null && x.SyncSourceGoneAt == null
                                && db.Materials.Any(source => source.Id == x.SyncSourceId && source.UserId == userId))
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.SyncSourceGoneAt, now));
            }),
        DeleteByUser<GroupMember>(),
        new(typeof(GroupNudge), AccountDataAction.Delete, "Phrases the user sent or got",
            (db, userId, _) => db.GroupNudges.Where(x => x.FromUserId == userId || x.ToUserId == userId).ExecuteDeleteAsync()),
        // Goes with the materials too; deleted first so the cascade has nothing left to find
        DeleteByUser<MaterialActivityEvent>(),
        DeleteByUser<MaterialDailyStat>(),
        DeleteByUser<MaterialMilestone>(),
        // Public links of the user stop working with the account
        DeleteByUser<ShareCard>(),
        // Essays with their drafts, reviews and corrections; those of a material would also go with it
        DeleteByUser<EssayReview>(),
        DeleteByUser<Essay>(),
        DeleteByUser<QuestionReview>(),
        DeleteByUser<QuestionProgress>(),
        DeleteByUser<QuestionReviewSession>(),
        DeleteByUser<FlashcardReview>(),
        DeleteByUser<DictionaryEntryProgress>(),
        DeleteByUser<FlashcardSession>(),
        // The answers to "set it up for you"
        DeleteByUser<OnboardingProfile>(),
        // Level tests and the levels they gave; guests' attempts have no user and go with the nightly cleanup
        new(typeof(LevelTestAttempt), AccountDataAction.Delete, "Level tests the user took",
            (db, userId, _) => db.LevelTestAttempts.Where(x => x.UserId == userId).ExecuteDeleteAsync()),
        DeleteByUser<LanguageLevel>(),
        // Sentences and definitions the user wrote, and what AI said about them
        DeleteByUser<WordExerciseAttempt>(),
        // The drills the user wrote, and what AI said about them
        DeleteByUser<SentenceDrillAttempt>(),
        DeleteByUser<Result>(),
        DeleteByUser<Attempt>(),
        DeleteByUser<Assessment>(),
        // Options, dictionary entries, files and material tags go with these by cascade
        DeleteByUser<Question>(),
        DeleteByUser<Note>(),
        DeleteByUser<Dictionary>(),
        DeleteByUser<MaterialShare>(),
        // The audio files are removed from storage by a background job after the rows
        DeleteByUser<MaterialPodcast>(),
        DeleteByUser<MaterialVideo>(),
        DeleteByUser<Material>(),
        DeleteByUser<Tag>(),
        DeleteByUser<LibraryRequest>(),
        DeleteByUser<UserNotification>(),
        // The chat stops getting anything at once
        DeleteByUser<TelegramLink>(),
        DeleteByUser<TelegramLinkToken>(),
        DeleteByUser<UserNotificationSettings>(),
        // Stuart's limits and the strikes behind them; his chats are never stored
        DeleteByUser<StuartSecurityEvent>(),
        DeleteByUser<StuartUserState>(),
        new(typeof(UserProfile), AccountDataAction.Delete,
            "The profile goes; accounts this user's link brought keep the count but no longer point to them",
            async (db, userId, tombstone) =>
            {
                await db.UserProfiles.Where(x => x.ReferredByUserId == userId)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.ReferredByUserId, tombstone));
                return await db.UserProfiles.Where(x => x.UserId == userId).ExecuteDeleteAsync();
            }),
        DeleteByUser<UserSubscription>(),
        // Credits left are gone with the account
        DeleteByUser<CreditWallet>(),

        new(typeof(DuoMembership), AccountDataAction.Delete,
            "A payer's Duo goes with them; a member leaves the payer's Duo, which stays",
            async (db, userId, _) =>
                await db.DuoMemberships.Where(x => x.UserId == userId).ExecuteDeleteAsync()
                + await db.DuoMemberships
                    .Where(x => x.MemberUserId == userId)
                    .ExecuteUpdateAsync(s => s
                        .SetProperty(x => x.MemberUserId, (Guid?)null)
                        .SetProperty(x => x.MemberEmail, (string?)null)
                        .SetProperty(x => x.JoinedAt, (DateTime?)null))),

        new(typeof(FeedbackSubmission), AccountDataAction.Delete,
            "Only a counter for the monthly limit, the key holds the user id",
            (db, userId, _) => db.FeedbackSubmissions
                .Where(x => x.SenderKey == FeedbackSenderKey(userId))
                .ExecuteDeleteAsync()),

        new(typeof(LibraryItem), AccountDataAction.Anonymize,
            "Other users already have copies; the material stays without the author's name and link to the account",
            (db, userId, _) => db.LibraryItems
                .Where(x => x.AuthorUserId == userId)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(x => x.AuthorUserId, Guid.Empty)
                    .SetProperty(x => x.AuthorNickname, DeletedAuthor)
                    .SetProperty(x => x.SourceMaterialId, (Guid?)null))),

        new(typeof(AiUsage), AccountDataAction.Anonymize,
            "AI costs stay in the totals; the rows get an id that belongs to nobody",
            (db, userId, tombstone) => db.AiUsages
                .Where(x => x.UserId == userId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.UserId, tombstone))),

        new(typeof(SpeechUsage), AccountDataAction.Anonymize,
            "Podcast voice costs stay in the totals; the rows get an id that belongs to nobody",
            (db, userId, tombstone) => db.SpeechUsages
                .Where(x => x.UserId == userId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.UserId, tombstone))),

        // All months of the user get the same new id, so the unique month key still holds
        new(typeof(AiUsageMonthly), AccountDataAction.Anonymize,
            "Monthly AI totals for cost reports",
            (db, userId, tombstone) => db.AiUsageMonthly
                .Where(x => x.UserId == userId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.UserId, tombstone))),

        new(typeof(CreditTransaction), AccountDataAction.Anonymize,
            "Credit purchases and their use stay for accounting; the rows get an id that belongs to nobody",
            (db, userId, tombstone) => db.CreditTransactions
                .Where(x => x.UserId == userId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.UserId, tombstone))),

        // Payment records are kept for accounting and tax; the link to the person goes
        new(typeof(SubscriptionEvent), AccountDataAction.Anonymize,
            "Billing records are kept for accounting; the user id is removed",
            (db, userId, _) => db.SubscriptionEvents
                .Where(x => x.UserId == userId)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.UserId, (Guid?)null))),

        new(typeof(AdminAuditEntry), AccountDataAction.Keep,
            "Actions of the library owner are a security record; a deleted admin's entries stay as they are",
            null),
    ];

    private static AccountDataRule DeleteByUser<T>() where T : class =>
        new(typeof(T), AccountDataAction.Delete, "Data of the user",
            (db, userId, _) => db.Set<T>()
                .Where(x => EF.Property<Guid>(x, "UserId") == userId)
                .ExecuteDeleteAsync());
}
