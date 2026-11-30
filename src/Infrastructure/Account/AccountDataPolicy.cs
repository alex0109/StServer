using Domain.Entities;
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
    public static readonly IReadOnlySet<Type> SharedTables = new HashSet<Type> { typeof(EssayPrompt) };

    // Children first: the cascades from materials then have little left to find
    public static readonly IReadOnlyList<AccountDataRule> Rules =
    [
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
        DeleteByUser<UserNotificationSettings>(),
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
