using Microsoft.EntityFrameworkCore;
using Domain.Entities;
using Domain.Utility.Ai;
using Domain.Utility.Material;

namespace Infrastructure.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
        
    }

    public DbSet<Material> Materials => Set<Material>();
    public DbSet<Question> Questions => Set<Question>();
    public DbSet<Assessment> Assessments => Set<Assessment>();
    public DbSet<Attempt> Attempts => Set<Attempt>();
    public DbSet<Result> Results => Set<Result>();
    public DbSet<Tag> Tags => Set<Tag>();
    public DbSet<MaterialTag> MaterialTags => Set<MaterialTag>();
    public DbSet<Option> Options => Set<Option>();
    public DbSet<Note> Notes => Set<Note>();
    public DbSet<MaterialPodcast> MaterialPodcasts => Set<MaterialPodcast>();
    public DbSet<SpeechUsage> SpeechUsages => Set<SpeechUsage>();
    public DbSet<MaterialVideo> MaterialVideos => Set<MaterialVideo>();
    public DbSet<Dictionary> Dictionaries => Set<Dictionary>();
    public DbSet<DictionaryEntry> DictionaryEntries => Set<DictionaryEntry>();
    public DbSet<DictionaryEntryProgress> DictionaryEntryProgresses => Set<DictionaryEntryProgress>();
    public DbSet<FlashcardSession> FlashcardSessions => Set<FlashcardSession>();
    public DbSet<FlashcardReview> FlashcardReviews => Set<FlashcardReview>();
    public DbSet<QuestionProgress> QuestionProgresses => Set<QuestionProgress>();
    public DbSet<QuestionReview> QuestionReviews => Set<QuestionReview>();
    public DbSet<QuestionReviewSession> QuestionReviewSessions => Set<QuestionReviewSession>();
    public DbSet<MaterialFile> MaterialFiles => Set<MaterialFile>();
    public DbSet<MaterialShare> MaterialShares => Set<MaterialShare>();
    public DbSet<UserSubscription> UserSubscriptions => Set<UserSubscription>();
    public DbSet<SubscriptionEvent> SubscriptionEvents => Set<SubscriptionEvent>();
    public DbSet<DuoMembership> DuoMemberships => Set<DuoMembership>();
    public DbSet<AiUsage> AiUsages => Set<AiUsage>();
    public DbSet<AiUsageMonthly> AiUsageMonthly => Set<AiUsageMonthly>();
    public DbSet<CreditWallet> CreditWallets => Set<CreditWallet>();
    public DbSet<CreditTransaction> CreditTransactions => Set<CreditTransaction>();
    public DbSet<UserNotificationSettings> UserNotificationSettings => Set<UserNotificationSettings>();
    public DbSet<UserNotification> UserNotifications => Set<UserNotification>();
    public DbSet<TelegramLink> TelegramLinks => Set<TelegramLink>();
    public DbSet<OnboardingProfile> OnboardingProfiles => Set<OnboardingProfile>();
    public DbSet<WordExerciseAttempt> WordExerciseAttempts => Set<WordExerciseAttempt>();
    public DbSet<SentenceDrillAttempt> SentenceDrillAttempts => Set<SentenceDrillAttempt>();
    public DbSet<TelegramLinkToken> TelegramLinkTokens => Set<TelegramLinkToken>();
    public DbSet<TelegramUpdate> TelegramUpdates => Set<TelegramUpdate>();
    public DbSet<StudyGroup> StudyGroups => Set<StudyGroup>();
    public DbSet<GroupMember> GroupMembers => Set<GroupMember>();
    public DbSet<MaterialSourceSnapshot> MaterialSourceSnapshots => Set<MaterialSourceSnapshot>();
    public DbSet<GroupDay> GroupDays => Set<GroupDay>();
    public DbSet<GroupNudge> GroupNudges => Set<GroupNudge>();
    public DbSet<UserProfile> UserProfiles => Set<UserProfile>();
    public DbSet<FeedbackSubmission> FeedbackSubmissions => Set<FeedbackSubmission>();
    public DbSet<LibraryItem> LibraryItems => Set<LibraryItem>();
    public DbSet<LibraryRequest> LibraryRequests => Set<LibraryRequest>();
    public DbSet<AdminAuditEntry> AdminAuditEntries => Set<AdminAuditEntry>();
    public DbSet<MaterialActivityEvent> MaterialActivityEvents => Set<MaterialActivityEvent>();
    public DbSet<MaterialDailyStat> MaterialDailyStats => Set<MaterialDailyStat>();
    public DbSet<MaterialMilestone> MaterialMilestones => Set<MaterialMilestone>();
    public DbSet<ShareCard> ShareCards => Set<ShareCard>();
    public DbSet<Essay> Essays => Set<Essay>();
    public DbSet<EssayDraft> EssayDrafts => Set<EssayDraft>();
    public DbSet<EssayReview> EssayReviews => Set<EssayReview>();
    public DbSet<EssayCorrection> EssayCorrections => Set<EssayCorrection>();
    public DbSet<EssayPrompt> EssayPrompts => Set<EssayPrompt>();
    public DbSet<LevelTestAttempt> LevelTestAttempts => Set<LevelTestAttempt>();
    public DbSet<LanguageLevel> LanguageLevels => Set<LanguageLevel>();
    public DbSet<StuartSecurityEvent> StuartSecurityEvents => Set<StuartSecurityEvent>();
    public DbSet<StuartUserState> StuartUserStates => Set<StuartUserState>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Answers come one at a time; two sent at once must not both count, so a save checks UpdatedAt
        modelBuilder.Entity<LevelTestAttempt>(entity =>
        {
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Answers).HasColumnType("jsonb");
            entity.Property(x => x.Breakdown).HasColumnType("jsonb");
            entity.Property(x => x.Writing).HasColumnType("jsonb");
            entity.Property(x => x.UpdatedAt).IsConcurrencyToken();
            entity.HasIndex(x => new { x.UserId, x.FinishedAt });
            // The cleanup looks for old guests' and unfinished attempts
            entity.HasIndex(x => x.CreatedAt);
        });

        // One level per user and language
        modelBuilder.Entity<LanguageLevel>().HasKey(x => new { x.UserId, x.Language });

        modelBuilder.Entity<Material>()
            .Property(x => x.Id)
            .HasDefaultValueSql("gen_random_uuid()");
        
        modelBuilder.Entity<Material>()
            .Property(x => x.Content)
            .HasColumnType("jsonb");

        // One row of answers per user
        modelBuilder.Entity<OnboardingProfile>().HasKey(x => x.UserId);

        // The id is the client's; a word's attempts go with the word
        modelBuilder.Entity<WordExerciseAttempt>(entity =>
        {
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Feedback).HasColumnType("jsonb");
            entity.HasIndex(x => new { x.UserId, x.CreatedAt });
            entity.HasOne<DictionaryEntry>().WithMany().HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.Cascade);
        });

        // A standalone drill: the id is the client's, no spaced-repetition and no link to a word entry
        modelBuilder.Entity<SentenceDrillAttempt>(entity =>
        {
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Feedback).HasColumnType("jsonb");
            entity.HasIndex(x => new { x.UserId, x.CreatedAt });
            // Recurring mistakes read the newest finished drills of a user
            entity.HasIndex(x => new { x.UserId, x.Status, x.CompletedAt });
        });

        // One material per create request of a user
        modelBuilder.Entity<Material>()
            .HasIndex(x => new { x.UserId, x.CreateRequestId })
            .IsUnique()
            .HasFilter("\"CreateRequestId\" IS NOT NULL");
        
        modelBuilder.Entity<Question>()
            .Property(x => x.Id)
            .HasDefaultValueSql("gen_random_uuid()");
        
        modelBuilder.Entity<Question>()
            .HasOne(a => a.Material)
            .WithMany(m => m.Questions)
            .HasForeignKey(a => a.MaterialId)
            .OnDelete(DeleteBehavior.Cascade);
        
        modelBuilder.Entity<Question>()
            .HasOne(a => a.Note)
            .WithMany(m => m.Questions)
            .HasForeignKey(a => a.NoteId)
            .OnDelete(DeleteBehavior.Cascade);
        
        modelBuilder.Entity<Question>()
            .HasOne(q => q.DictionaryEntry)
            .WithOne(e => e.Question)
            .HasForeignKey<Question>(q => q.DictionaryEntryId)
            .OnDelete(DeleteBehavior.Cascade);
        
        modelBuilder.Entity<Question>().HasIndex(q => q.NoteId);

        // Question count per user (overview, limits)
        modelBuilder.Entity<Question>().HasIndex(q => q.UserId);

        // Purge of soft-deleted questions only looks at deleted rows
        modelBuilder.Entity<Question>()
            .HasIndex(q => q.DeletedAt, "IX_Questions_DeletedAt")
            .HasFilter("\"DeletedAt\" IS NOT NULL");

        // The plain foreign key indexes stay: the source key indexes below are partial and can't replace them
        modelBuilder.Entity<Question>().HasIndex(x => x.MaterialId, "IX_Questions_MaterialId");
        modelBuilder.Entity<Option>().HasIndex(x => x.QuestionId, "IX_Options_QuestionId");

        // A row of a copy that came from its source has the source's key, once per container. A question deleted
        // from the source stays for its history, so only live ones count
        modelBuilder.Entity<Question>()
            .HasIndex(x => new { x.MaterialId, x.SourceKey }, "IX_Questions_MaterialId_SourceKey")
            .IsUnique()
            .HasFilter("\"SourceKey\" IS NOT NULL AND \"DeletedAt\" IS NULL");
        modelBuilder.Entity<Note>()
            .HasIndex(x => new { x.MaterialId, x.SourceKey }, "IX_Notes_MaterialId_SourceKey")
            .IsUnique()
            .HasFilter("\"SourceKey\" IS NOT NULL");
        modelBuilder.Entity<Dictionary>()
            .HasIndex(x => new { x.MaterialId, x.SourceKey }, "IX_Dictionaries_MaterialId_SourceKey")
            .IsUnique()
            .HasFilter("\"SourceKey\" IS NOT NULL");
        modelBuilder.Entity<DictionaryEntry>()
            .HasIndex(x => new { x.DictionaryId, x.SourceKey }, "IX_DictionaryEntries_DictionaryId_SourceKey")
            .IsUnique()
            .HasFilter("\"SourceKey\" IS NOT NULL");
        modelBuilder.Entity<Option>()
            .HasIndex(x => new { x.QuestionId, x.SourceKey }, "IX_Options_QuestionId_SourceKey")
            .IsUnique()
            .HasFilter("\"SourceKey\" IS NOT NULL");

        // Locked copies of a source, for its updates
        modelBuilder.Entity<Material>()
            .HasIndex(x => new { x.SyncSourceType, x.SyncSourceId, x.SyncedVersion }, "IX_Materials_SyncSource")
            .HasFilter("\"LockedAt\" IS NOT NULL");

        modelBuilder.Entity<Assessment>()
            .Property(x => x.Id)
            .HasDefaultValueSql("gen_random_uuid()");
        
        modelBuilder.Entity<Assessment>()
            .HasOne(a => a.Material)
            .WithMany(m => m.Assessments)
            .HasForeignKey(a => a.MaterialId)
            .OnDelete(DeleteBehavior.Cascade);
        
        modelBuilder.Entity<Attempt>()
            .Property(x => x.Id)
            .HasDefaultValueSql("gen_random_uuid()");
        
        modelBuilder.Entity<Attempt>()
            .HasOne(a => a.Assessment)
            .WithMany(m => m.Attempts)
            .HasForeignKey(a => a.AssessmentId)
            .OnDelete(DeleteBehavior.Cascade);

        // Statistics and streak: finished attempts of a user by finish time
        modelBuilder.Entity<Attempt>()
            .HasIndex(a => new { a.UserId, a.AttemptStatus, a.FinishedAt });

        // Cleanup of abandoned attempts
        modelBuilder.Entity<Attempt>()
            .HasIndex(a => new { a.AttemptStatus, a.StartedAt });
        
        modelBuilder.Entity<Result>()
            .Property(x => x.Id)
            .HasDefaultValueSql("gen_random_uuid()");
        
        modelBuilder.Entity<Result>()
            .HasOne(a => a.Attempt)
            .WithMany(m => m.Results)
            .HasForeignKey(a => a.AttemptId)
            .OnDelete(DeleteBehavior.Cascade);
        
        modelBuilder.Entity<Result>()
            .HasOne(r => r.Question)
            .WithMany(q => q.Results)
            .HasForeignKey(r => r.QuestionId)
            .OnDelete(DeleteBehavior.Cascade);

        // Statistics: all answers of a user, optionally in a time range
        modelBuilder.Entity<Result>()
            .HasIndex(r => new { r.UserId, r.AnsweredAt });
        
        modelBuilder.Entity<Tag>()
            .Property(x => x.Id)
            .HasDefaultValueSql("gen_random_uuid()");

        modelBuilder.Entity<Tag>()
            .HasIndex(x => x.UserId);
        
        modelBuilder.Entity<MaterialTag>()
            .HasKey(mt => new { mt.MaterialId, mt.TagId });
        
        modelBuilder.Entity<MaterialTag>()
            .HasOne(mt => mt.Material)
            .WithMany(m => m.MaterialTags)
            .HasForeignKey(mt => mt.MaterialId);
        
        modelBuilder.Entity<MaterialTag>()
            .HasOne(mt => mt.Tag)
            .WithMany(t => t.MaterialTags)
            .HasForeignKey(mt => mt.TagId);
        
        // The app always sets option ids itself. As a database-generated key, a new option with its
        // id already set, added to a loaded question, looked like an existing row to EF: it was
        // updated instead of inserted, and the save failed
        modelBuilder.Entity<Option>()
            .Property(x => x.Id)
            .HasDefaultValueSql("gen_random_uuid()")
            .ValueGeneratedNever();
        
        modelBuilder.Entity<Option>()
            .HasOne(o => o.Question)
            .WithMany(q => q.Options)
            .HasForeignKey(o => o.QuestionId)
            .OnDelete(DeleteBehavior.Cascade);
        
        modelBuilder.Entity<Note>()
            .Property(x => x.Id)
            .HasDefaultValueSql("gen_random_uuid()");
        
        modelBuilder.Entity<Note>()
            .Property(x => x.DrawingContent)
            .HasColumnType("jsonb");
        
        modelBuilder.Entity<Note>()
            .HasOne(a => a.Material)
            .WithMany(m => m.Notes)
            .HasForeignKey(a => a.MaterialId)
            .OnDelete(DeleteBehavior.Cascade);
        
        modelBuilder.Entity<Note>(entity =>
        {
            entity.HasOne(x => x.File)
                .WithMany()
                .HasForeignKey(x => x.FileId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(x => x.MaterialId);
            entity.HasIndex(x => x.UserId);
            entity.HasIndex(x => new { x.MaterialId, x.UserId });

            // Summary is a text note, and a material has at most one
            entity.HasIndex(x => x.MaterialId, "IX_Notes_SingleSummary")
                .IsUnique()
                .HasFilter("\"Type\" = 3");

            entity.Property(x => x.EssayReview)
                .HasColumnType("jsonb");

            entity.ToTable(t =>
            {
                t.HasCheckConstraint(
                    "CK_Note_TypeConsistency",
                    """
                    ("Type" = 0 AND "DrawingContent" IS NULL AND "FileId" IS NULL) OR
                    ("Type" = 1 AND "TextContent" IS NULL AND "FileId" IS NULL) OR
                    ("Type" = 3 AND "DrawingContent" IS NULL AND "FileId" IS NULL) OR
                    ("Type" = 4 AND "DrawingContent" IS NULL AND "FileId" IS NULL)
                    """);

                // Only an essay has a task, an exam format and a review
                t.HasCheckConstraint(
                    "CK_Note_EssayFields",
                    """
                    "Type" = 4 OR ("EssayTask" IS NULL AND "EssayReview" IS NULL AND "EssayFormat" IS NULL)
                    """);
            });
        });
        
        modelBuilder.Entity<Dictionary>(entity =>
        {
            entity.Property(x => x.Id)
                .HasDefaultValueSql("gen_random_uuid()");

            entity.HasOne(d => d.Material)
                .WithMany(m => m.Dictionaries)
                .HasForeignKey(d => d.MaterialId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(x => x.MaterialId);
            entity.HasIndex(x => x.UserId);
            entity.HasIndex(x => new { x.MaterialId, x.UserId });
        });

        modelBuilder.Entity<DictionaryEntry>(entity =>
        {
            entity.Property(x => x.Id)
                .HasDefaultValueSql("gen_random_uuid()");

            entity.HasOne(e => e.Dictionary)
                .WithMany(d => d.Entries)
                .HasForeignKey(e => e.DictionaryId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(x => new { x.DictionaryId, x.Position });
        });

        modelBuilder.Entity<DictionaryEntryProgress>(entity =>
        {
            entity.HasKey(x => x.EntryId);

            entity.HasOne(p => p.Entry)
                .WithOne(e => e.Progress)
                .HasForeignKey<DictionaryEntryProgress>(p => p.EntryId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(x => new { x.UserId, x.Due });
        });

        modelBuilder.Entity<QuestionProgress>(entity =>
        {
            entity.HasKey(x => x.QuestionId);

            entity.HasOne(p => p.Question)
                .WithOne(q => q.Progress)
                .HasForeignKey<QuestionProgress>(p => p.QuestionId)
                .OnDelete(DeleteBehavior.Cascade);

            // The review queue: what is due for a user
            entity.HasIndex(x => new { x.UserId, x.Due });
        });

        modelBuilder.Entity<QuestionReview>(entity =>
        {
            entity.Property(x => x.Id)
                .ValueGeneratedNever();

            entity.HasOne(r => r.Question)
                .WithMany(q => q.Reviews)
                .HasForeignKey(r => r.QuestionId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(x => new { x.QuestionId, x.ReviewedAt });

            // One review per question per attempt: finishing an attempt twice schedules nothing new
            entity.HasIndex(x => new { x.AttemptId, x.QuestionId })
                .IsUnique()
                .HasFilter("\"AttemptId\" IS NOT NULL");

            // The log outlives its session, a question is answered once per session
            entity.HasOne(r => r.Session)
                .WithMany(s => s.Reviews)
                .HasForeignKey(r => r.SessionId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(x => new { x.SessionId, x.QuestionId })
                .IsUnique()
                .HasFilter("\"SessionId\" IS NOT NULL");
        });

        modelBuilder.Entity<QuestionReviewSession>(entity =>
        {
            entity.Property(x => x.Id)
                .HasDefaultValueSql("gen_random_uuid()");

            entity.HasIndex(x => new { x.UserId, x.StartedAt });
        });

        modelBuilder.Entity<FlashcardSession>(entity =>
        {
            entity.Property(x => x.Id)
                .HasDefaultValueSql("gen_random_uuid()");

            entity.HasOne(s => s.Dictionary)
                .WithMany(d => d.FlashcardSessions)
                .HasForeignKey(s => s.DictionaryId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(x => new { x.DictionaryId, x.UserId });

            // Cleanup of sessions that were never finished
            entity.HasIndex(x => x.StartedAt, "IX_FlashcardSessions_Unfinished")
                .HasFilter("\"FinishedAt\" IS NULL");
        });

        modelBuilder.Entity<FlashcardReview>(entity =>
        {
            // Id comes from the client, so a retried request does not create a duplicate
            entity.Property(x => x.Id)
                .ValueGeneratedNever();

            entity.HasOne(r => r.Session)
                .WithMany(s => s.Reviews)
                .HasForeignKey(r => r.SessionId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasOne(r => r.Entry)
                .WithMany(e => e.Reviews)
                .HasForeignKey(r => r.EntryId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(x => new { x.EntryId, x.ReviewedAt });
            entity.HasIndex(x => new { x.UserId, x.ReviewedAt });
        });
        
        modelBuilder.Entity<MaterialShare>(entity =>
        {
            entity.Property(x => x.Id)
                .HasDefaultValueSql("gen_random_uuid()");

            entity.HasOne(s => s.Material)
                .WithMany(m => m.Shares)
                .HasForeignKey(s => s.MaterialId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(x => x.Token).IsUnique();
            entity.HasIndex(x => new { x.MaterialId, x.UserId });
        });

        modelBuilder.Entity<Material>()
            .HasIndex(x => new { x.UserId, x.ImportedFromMaterialId });

        modelBuilder.Entity<UserSubscription>(entity =>
        {
            entity.HasKey(x => x.UserId);

            // A provider's ids point at exactly one user
            entity.HasIndex(x => new { x.Provider, x.ProviderSubscriptionId })
                .IsUnique()
                .HasFilter("\"ProviderSubscriptionId\" IS NOT NULL");
            entity.HasIndex(x => new { x.Provider, x.ProviderCustomerId })
                .IsUnique()
                .HasFilter("\"ProviderCustomerId\" IS NOT NULL");
        });

        modelBuilder.Entity<DuoMembership>(entity =>
        {
            entity.HasKey(x => x.UserId);

            // A person is on one Duo at most, and a link opens exactly one
            entity.HasIndex(x => x.MemberUserId)
                .IsUnique()
                .HasFilter("\"MemberUserId\" IS NOT NULL");
            entity.HasIndex(x => x.InviteTokenHash)
                .IsUnique()
                .HasFilter("\"InviteTokenHash\" IS NOT NULL");
        });

        modelBuilder.Entity<SubscriptionEvent>(entity =>
        {
            entity.Property(x => x.Id)
                .ValueGeneratedNever();

            entity.Property(x => x.Payload)
                .HasColumnType("jsonb");

            // Repeated deliveries of one event are stored once
            entity.HasIndex(x => new { x.Provider, x.ProviderEventId })
                .IsUnique();
            entity.HasIndex(x => x.ReceivedAt);
            entity.HasIndex(x => x.UserId);
        });

        modelBuilder.Entity<AiUsage>(entity =>
        {
            entity.Property(x => x.Id)
                .ValueGeneratedNever();

            // Quota count: user, feature and month
            entity.HasIndex(x => new { x.UserId, x.Feature, x.CreatedAt });
            entity.HasIndex(x => new { x.Status, x.CreatedAt });
            entity.HasIndex(x => x.CreatedAt);
            // Lifetime trial and credit block counts
            entity.HasIndex(x => new { x.UserId, x.Source, x.Feature });

            // Rows from before units and sources: one request paid from the quota
            entity.Property(x => x.Units).HasDefaultValue(1);
            entity.Property(x => x.Source).HasDefaultValue(AiUsageSource.Quota);
            entity.Property(x => x.EstimatedCost).HasPrecision(12, 6);
        });

        modelBuilder.Entity<CreditWallet>(entity =>
        {
            entity.HasKey(x => x.UserId);
        });

        modelBuilder.Entity<CreditTransaction>(entity =>
        {
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.HasIndex(x => x.IdempotencyKey).IsUnique();
            entity.HasIndex(x => new { x.UserId, x.CreatedAt });
            entity.HasIndex(x => x.StripeReference);
        });

        modelBuilder.Entity<AiUsageMonthly>(entity =>
        {
            entity.Property(x => x.Id)
                .HasDefaultValueSql("gen_random_uuid()");

            entity.HasIndex(x => new { x.UserId, x.Year, x.Month, x.Feature, x.Provider, x.Model })
                .IsUnique();
        });

        modelBuilder.Entity<UserNotificationSettings>(entity =>
        {
            entity.HasKey(x => x.UserId);
        });

        // No FK to the settings: either row can exist first
        modelBuilder.Entity<UserProfile>(entity =>
        {
            entity.HasKey(x => x.UserId);
        });

        modelBuilder.Entity<UserNotification>(entity =>
        {
            entity.Property(x => x.Id)
                .ValueGeneratedNever();

            entity.Property(x => x.Data)
                .HasColumnType("jsonb");

            // A reminder of one kind is made once per day or week, even if the job runs twice
            entity.HasIndex(x => new { x.UserId, x.Type, x.PeriodKey })
                .IsUnique();

            entity.HasIndex(x => new { x.UserId, x.CreatedAt });

            // What the Telegram sender still has to send: a few rows, read every minute
            entity.HasIndex(x => x.TelegramNextAttemptAt, "IX_UserNotifications_TelegramPending")
                .HasFilter("\"TelegramQueuedAt\" IS NOT NULL AND \"TelegramSentAt\" IS NULL AND \"TelegramFailedAt\" IS NULL");
        });

        modelBuilder.Entity<TelegramLink>(entity =>
        {
            entity.HasKey(x => x.UserId);

            // One user per chat
            entity.HasIndex(x => x.ChatId)
                .IsUnique();
        });

        modelBuilder.Entity<TelegramLinkToken>(entity =>
        {
            entity.Property(x => x.Id)
                .ValueGeneratedNever();

            entity.HasIndex(x => x.TokenHash)
                .IsUnique();

            entity.HasIndex(x => x.UserId);
        });

        modelBuilder.Entity<StudyGroup>(entity =>
        {
            entity.Property(x => x.Id)
                .ValueGeneratedNever();

            entity.HasIndex(x => x.InviteToken)
                .IsUnique();

            entity.HasIndex(x => x.OwnerUserId);

            // The groups that follow a source, for the job that keeps their copies current
            entity.HasIndex(x => new { x.SourceType, x.SourceId })
                .HasFilter("\"ArchivedAt\" IS NULL");
        });

        modelBuilder.Entity<GroupMember>(entity =>
        {
            entity.Property(x => x.Id)
                .ValueGeneratedNever();

            entity.Ignore(x => x.IsActive);

            entity.HasOne(x => x.Group)
                .WithMany(x => x.Members)
                .HasForeignKey(x => x.GroupId)
                .OnDelete(DeleteBehavior.Cascade);

            // A deleted copy leaves the membership without a material, not without a member
            entity.HasOne<Material>()
                .WithMany()
                .HasForeignKey(x => x.MaterialId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasIndex(x => new { x.GroupId, x.UserId })
                .IsUnique();

            entity.HasIndex(x => x.UserId);
        });

        modelBuilder.Entity<GroupNudge>(entity =>
        {
            entity.Property(x => x.Id)
                .ValueGeneratedNever();

            entity.HasOne(x => x.Group)
                .WithMany()
                .HasForeignKey(x => x.GroupId)
                .OnDelete(DeleteBehavior.Cascade);

            // One per pair a day
            entity.HasIndex(x => new { x.FromUserId, x.ToUserId, x.LocalDate })
                .IsUnique();

            entity.HasIndex(x => x.ToUserId);
            entity.HasIndex(x => x.CreatedAt);
        });

        modelBuilder.Entity<GroupDay>(entity =>
        {
            entity.HasKey(x => new { x.GroupId, x.LocalDate });

            entity.HasOne(x => x.Group)
                .WithMany()
                .HasForeignKey(x => x.GroupId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<MaterialSourceSnapshot>(entity =>
        {
            entity.HasKey(x => x.MaterialId);

            entity.HasOne(x => x.Material)
                .WithMany()
                .HasForeignKey(x => x.MaterialId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.Property(x => x.Snapshot)
                .HasColumnType("jsonb");
        });

        modelBuilder.Entity<TelegramUpdate>(entity =>
        {
            entity.HasKey(x => x.UpdateId);

            entity.Property(x => x.UpdateId)
                .ValueGeneratedNever();

            entity.HasIndex(x => x.ReceivedAt);
        });

        modelBuilder.Entity<LibraryItem>(entity =>
        {
            entity.Property(x => x.Id)
                .ValueGeneratedNever();

            entity.Property(x => x.Snapshot)
                .HasColumnType("jsonb");

            // The catalogue: newest published first
            entity.HasIndex(x => new { x.Status, x.PublishedAt });
            entity.HasIndex(x => x.AuthorUserId);
        });

        modelBuilder.Entity<LibraryRequest>(entity =>
        {
            entity.Property(x => x.Id)
                .ValueGeneratedNever();

            entity.Property(x => x.Snapshot)
                .HasColumnType("jsonb");

            // Review queue, the author's own list, and "is something about this already waiting"
            entity.HasIndex(x => new { x.Status, x.CreatedAt });
            entity.HasIndex(x => new { x.UserId, x.Status });
            entity.HasIndex(x => new { x.LibraryItemId, x.Status });
            entity.HasIndex(x => new { x.MaterialId, x.Status });
        });

        modelBuilder.Entity<MaterialPodcast>(entity =>
        {
            entity.Property(x => x.Id)
                .ValueGeneratedNever();

            entity.Property(x => x.Script)
                .HasColumnType("jsonb");

            entity.HasOne(x => x.Material)
                .WithMany()
                .HasForeignKey(x => x.MaterialId)
                .OnDelete(DeleteBehavior.Cascade);

            // One podcast per material: a new one replaces it
            entity.HasIndex(x => x.MaterialId).IsUnique();
            entity.HasIndex(x => x.UserId);
        });

        modelBuilder.Entity<MaterialVideo>(entity =>
        {
            entity.Property(x => x.Id)
                .ValueGeneratedNever();

            entity.Property(x => x.Transcript)
                .HasColumnType("jsonb");

            entity.HasOne(x => x.Material)
                .WithMany()
                .HasForeignKey(x => x.MaterialId)
                .OnDelete(DeleteBehavior.Cascade);

            // One set of subtitles per material: processing again replaces it
            entity.HasIndex(x => x.MaterialId).IsUnique();
            entity.HasIndex(x => x.UserId);
        });

        modelBuilder.Entity<SpeechUsage>(entity =>
        {
            entity.Property(x => x.Id)
                .ValueGeneratedNever();

            // Costs are read by day
            entity.HasIndex(x => x.CreatedAt);
            entity.HasIndex(x => x.UserId);
        });

        // "Already imported" for library cards
        modelBuilder.Entity<Material>()
            .HasIndex(x => new { x.UserId, x.ImportedFromLibraryItemId });

        modelBuilder.Entity<AdminAuditEntry>(entity =>
        {
            entity.Property(x => x.Id)
                .ValueGeneratedNever();

            entity.HasIndex(x => x.CreatedAt);
        });

        // Stuart's security log: no message content, deleted after 90 days
        modelBuilder.Entity<StuartSecurityEvent>(entity =>
        {
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Category).HasMaxLength(40);
            entity.HasIndex(x => new { x.UserId, x.CreatedAt });
            entity.HasIndex(x => x.CreatedAt);
        });

        modelBuilder.Entity<StuartUserState>(entity =>
        {
            entity.HasKey(x => x.UserId);
            entity.Property(x => x.UserId).ValueGeneratedNever();
            entity.HasIndex(x => x.FlaggedAt);
        });

        modelBuilder.Entity<FeedbackSubmission>(entity =>
        {
            entity.Property(x => x.Id)
                .ValueGeneratedNever();

            // Monthly count per sender
            entity.HasIndex(x => new { x.SenderKey, x.CreatedAt });
            entity.HasIndex(x => x.CreatedAt);
        });

        modelBuilder.Entity<MaterialFile>()
            .HasOne(x => x.Material)
            .WithMany(m => m.MaterialFiles)
            .HasForeignKey(x => x.MaterialId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<MaterialActivityEvent>(entity =>
        {
            entity.Property(x => x.Id)
                .ValueGeneratedNever();

            entity.Property(x => x.Payload)
                .HasColumnType("jsonb");

            // History goes with its material; words and questions are not referenced, so deleting one keeps it
            entity.HasOne(x => x.Material)
                .WithMany()
                .HasForeignKey(x => x.MaterialId)
                .OnDelete(DeleteBehavior.Cascade);

            // A retry or a second backfill can't add an event twice
            entity.HasIndex(x => x.DedupeKey).IsUnique();

            // History of one material
            entity.HasIndex(x => new { x.UserId, x.MaterialId, x.OccurredAt });
            entity.HasIndex(x => new { x.MaterialId, x.OccurredAt });
            // Active time is counted on the user's whole stream, materials taking turns in "Today"
            entity.HasIndex(x => new { x.UserId, x.OccurredAt });
            // Dirty tracking of the daily stats: events written since the last run
            entity.HasIndex(x => x.CreatedAt);
        });

        modelBuilder.Entity<MaterialDailyStat>(entity =>
        {
            // One row per day of a material; the key is what the job upserts on
            entity.HasKey(x => new { x.UserId, x.MaterialId, x.LocalDate });

            entity.HasOne(x => x.Material)
                .WithMany()
                .HasForeignKey(x => x.MaterialId)
                .OnDelete(DeleteBehavior.Cascade);

            // The daily job looks again at the rows it wrote lately
            entity.HasIndex(x => x.UpdatedAt);
        });

        modelBuilder.Entity<MaterialMilestone>(entity =>
        {
            entity.Property(x => x.Id)
                .ValueGeneratedNever();

            entity.HasOne(x => x.Material)
                .WithMany()
                .HasForeignKey(x => x.MaterialId)
                .OnDelete(DeleteBehavior.Cascade);

            // Each step once, also when two evaluations run at the same time; the user is in the key
            // so a material shared in a study group later still gives everyone their own
            entity.HasIndex(x => new { x.UserId, x.MaterialId, x.Type, x.Threshold }).IsUnique();
        });

        modelBuilder.Entity<ShareCard>(entity =>
        {
            entity.Property(x => x.Id)
                .ValueGeneratedNever();

            entity.Property(x => x.Snapshot)
                .HasColumnType("jsonb");

            // The public page finds a card by its slug only
            entity.HasIndex(x => x.PublicSlug).IsUnique();

            // The author's list of cards
            entity.HasIndex(x => new { x.UserId, x.CreatedAt });
        });

        modelBuilder.Entity<Essay>(entity =>
        {
            entity.Property(x => x.Id).ValueGeneratedNever();

            // An essay of a material goes with it, like everything else of the material
            entity.HasOne(x => x.Material)
                .WithMany(m => m.Essays)
                .HasForeignKey(x => x.MaterialId)
                .OnDelete(DeleteBehavior.Cascade);

            // A removed library topic leaves the essays written on it; they keep a copy of its text
            entity.HasOne(x => x.Prompt)
                .WithMany()
                .HasForeignKey(x => x.PromptId)
                .OnDelete(DeleteBehavior.SetNull);

            // The list of essays, newest first, and its language filter
            entity.HasIndex(x => new { x.UserId, x.UpdatedAt });
            entity.HasIndex(x => new { x.UserId, x.Language });
            entity.HasIndex(x => x.MaterialId);

            // One essay per essay note: the move from notes can run any number of times
            entity.HasIndex(x => x.LegacyNoteId)
                .IsUnique()
                .HasFilter("\"LegacyNoteId\" IS NOT NULL");
        });

        modelBuilder.Entity<EssayDraft>(entity =>
        {
            entity.Property(x => x.Id).ValueGeneratedNever();

            entity.HasOne(x => x.Essay)
                .WithMany(e => e.Drafts)
                .HasForeignKey(x => x.EssayId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(x => new { x.EssayId, x.VersionNumber }).IsUnique();
            entity.Property(x => x.ChallengeWords).HasColumnType("jsonb");
        });

        modelBuilder.Entity<EssayReview>(entity =>
        {
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.Criteria).HasColumnType("jsonb");
            entity.Property(x => x.Strengths).HasColumnType("jsonb");
            entity.Property(x => x.Improvements).HasColumnType("jsonb");
            entity.Property(x => x.UsedChallengeWords).HasColumnType("jsonb");

            entity.HasOne(x => x.Draft)
                .WithMany(d => d.Reviews)
                .HasForeignKey(x => x.DraftId)
                .OnDelete(DeleteBehavior.Cascade);

            // At most one live review per draft: a double click can't start two
            entity.HasIndex(x => x.DraftId, "IX_EssayReviews_OneLivePerDraft")
                .IsUnique()
                .HasFilter("\"Status\" IN (0, 1)");

            // Statistics and recurring mistakes of a user
            entity.HasIndex(x => new { x.UserId, x.CreatedAt });
        });

        modelBuilder.Entity<EssayCorrection>(entity =>
        {
            entity.Property(x => x.Id).ValueGeneratedNever();

            entity.HasOne(x => x.Review)
                .WithMany(r => r.Corrections)
                .HasForeignKey(x => x.ReviewId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasIndex(x => new { x.ReviewId, x.Position });
        });

        // Words and cards made from essay corrections keep a link to it; they stay when the essay is deleted
        modelBuilder.Entity<Question>()
            .HasOne(x => x.SourceCorrection)
            .WithMany()
            .HasForeignKey(x => x.SourceCorrectionId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<Question>()
            .HasIndex(x => x.SourceCorrectionId)
            .HasFilter("\"SourceCorrectionId\" IS NOT NULL");

        modelBuilder.Entity<DictionaryEntry>()
            .HasOne(x => x.SourceCorrection)
            .WithMany()
            .HasForeignKey(x => x.SourceCorrectionId)
            .OnDelete(DeleteBehavior.SetNull);

        modelBuilder.Entity<DictionaryEntry>()
            .HasIndex(x => x.SourceCorrectionId)
            .HasFilter("\"SourceCorrectionId\" IS NOT NULL");

        // One "From my essays" material per user and essay language
        modelBuilder.Entity<Material>()
            .HasIndex(x => new { x.UserId, x.AutoEssayLanguage })
            .IsUnique()
            .HasFilter("\"AutoEssayLanguage\" IS NOT NULL");

        modelBuilder.Entity<EssayPrompt>(entity =>
        {
            entity.Property(x => x.Id).ValueGeneratedNever();

            entity.HasIndex(x => x.SeedKey)
                .IsUnique()
                .HasFilter("\"SeedKey\" IS NOT NULL");

            // The topic picker filters by these
            entity.HasIndex(x => new { x.Language, x.Level, x.TaskType, x.IsActive });
        });

        // Codes of "join" links are unique; most users have none, so only the ones set are indexed
        modelBuilder.Entity<UserProfile>()
            .HasIndex(x => x.ReferralCode)
            .IsUnique()
            .HasFilter("\"ReferralCode\" IS NOT NULL");

        // Sign-ups each link brought, for the admin panel
        modelBuilder.Entity<UserProfile>()
            .HasIndex(x => x.ReferredByUserId)
            .HasFilter("\"ReferredByUserId\" IS NOT NULL");
    }
}