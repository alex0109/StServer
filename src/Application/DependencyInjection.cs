using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Application.Admin;
using Application.Ai;
using Application.Email;
using Application.Notifications;
using Application.Review;
using Application.Limits;
using Application.Evaluators;
using Application.Interfaces;
using Application.MaterialHistory;
using Application.MaterialHistory.Milestones;
using Application.ShareCards;
using Application.Schedulers;
using Application.Schedulers.Fsrs;
using Application.ScoreCalculators;
using Application.Services;
using Application.Ai.Pricing;
using Application.Services.Ai;

namespace Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(
        this IServiceCollection services,
        FlashcardSchedulerOptions? flashcardSchedulerOptions = null,
        AiOptions? aiOptions = null,
        EmailOptions? emailOptions = null,
        NotificationOptions? notificationOptions = null,
        AiPricingOptions? aiPricingOptions = null,
        ReviewOptions? reviewOptions = null,
        ContentLimitsOptions? contentLimitsOptions = null,
        PricingOptions? pricingOptions = null,
        MaterialHistoryOptions? materialHistoryOptions = null,
        Application.Essays.EssaysOptions? essaysOptions = null,
        Application.Sync.CopySyncOptions? copySyncOptions = null,
        Application.Telegram.TelegramOptions? telegramOptions = null,
        Application.Groups.GroupsOptions? groupsOptions = null,
        Application.Evaluators.WordTypingOptions? wordTypingOptions = null,
        Application.Onboarding.OnboardingOptions? onboardingOptions = null,
        Application.WordExercises.WordExercisesOptions? wordExercisesOptions = null)
    {
        services.AddSingleton(wordExercisesOptions ?? new Application.WordExercises.WordExercisesOptions());
        services.AddScoped<IWordExerciseService, WordExerciseService>();
        services.AddScoped<ISentenceTaskService, SentenceTaskService>();
        services.AddScoped<ISentenceDrillService, SentenceDrillService>();
        services.AddSingleton(onboardingOptions ?? new Application.Onboarding.OnboardingOptions());
        services.AddScoped<IOnboardingService, OnboardingService>();
        // The question banks are read from the assembly once
        services.AddSingleton<Application.LevelTest.LevelTestBanks>();
        services.AddScoped<ILevelTestService, LevelTestService>();
        services.AddScoped<ILanguageLevels, LanguageLevelReader>();
        services.AddSingleton(wordTypingOptions ?? new Application.Evaluators.WordTypingOptions());
        services.AddSingleton(telegramOptions ?? new Application.Telegram.TelegramOptions());
        services.AddScoped<ITelegramLinkService, TelegramLinkService>();
        services.AddScoped<ITelegramWebhookService, TelegramWebhookService>();
        services.AddScoped<ITelegramBotService, TelegramBotService>();
        services.AddScoped<ITelegramDeliveryService, TelegramDeliveryService>();
        services.AddSingleton(copySyncOptions ?? new Application.Sync.CopySyncOptions());
        services.AddScoped<Application.Interfaces.ISyncSource, Application.Sync.LibrarySnapshotSource>();
        services.AddScoped<Application.Interfaces.ISyncSource, Application.Groups.MaterialSyncSource>();
        services.AddScoped<Application.Groups.MaterialSourcePublisher>();
        services.AddScoped<Application.Groups.GroupStandings>();
        services.AddScoped<IGroupNotifications, Application.Groups.GroupNotifications>();
        services.AddSingleton(groupsOptions ?? new Application.Groups.GroupsOptions());
        services.AddScoped<IStudyGroupService, StudyGroupService>();
        services.AddScoped<Application.Sync.ICopySyncService, Application.Sync.CopySyncService>();
        services.AddScoped<Application.Sync.ILibraryCopyLockService, Application.Sync.LibraryCopyLockService>();
        services.AddScoped<Application.Jobs.CopySyncJob>();
        services.AddSingleton(pricingOptions ?? new PricingOptions());
        services.AddScoped<IMaterialService, MaterialService>();
        services.AddScoped<IQuestionService, QuestionService>();
        services.AddScoped<IAssessmentService, AssessmentService>();
        services.AddScoped<IAttemptService, AttemptService>();
        services.AddScoped<IOptionService, OptionService>();
        services.AddScoped<ITagService, TagService>();
        services.AddScoped<IStatisticsService, StatisticsService>();
        services.AddScoped<IAnswerEvaluationService, AnswerEvaluationService>();
        services.AddScoped<IAnswerNormalizer, AnswerNormalizer>();
        services.AddScoped<IAnswerValidationStep, ExactValidationStep>();
        services.AddScoped<IAnswerValidationStep, FuzzyValidationStep>();
        services.AddScoped<IAverageScoreCalculator, AverageScoreCalculator>();
        services.AddScoped<IDifficultyWeightProvider, ExponentialDifficultyWeightProvider>();
        services.AddScoped<INonLinearDifficultyScoreCalculator, NonLinearDifficultyScoreCalculator>();
        services.AddScoped<ISuccessBonusScoreCalculator>(sp => new SuccessBonusScoreCalculator(bonusFactor: 0.5));
        services.AddScoped<IAttemptScoringService, AttemptScoringService>();
        services.AddScoped<IReviewRatingResolver, ConfidenceReviewRatingResolver>();
        services.AddScoped<INoteService, NoteService>();
        services.AddScoped<IDictionaryService, DictionaryService>();
        services.AddScoped<IWordQuizService, WordQuizService>();
        services.AddScoped<IFlashcardService, FlashcardService>();
        services.AddScoped<IMaterialShareService, MaterialShareService>();
        services.AddScoped<ILimitsService, LimitsService>();
        services.AddSingleton(contentLimitsOptions ?? new ContentLimitsOptions());
        services.AddScoped<ISubscriptionTierProvider, SubscriptionTierProvider>();
        services.AddScoped<IContentLimits, ContentLimits>();
        services.AddSingleton(emailOptions ?? new EmailOptions());
        services.AddScoped<IFeedbackService, FeedbackService>();
        services.AddScoped<ILibraryService, LibraryService>();
        services.AddScoped<ILibraryAdminService, LibraryAdminService>();
        services.AddSingleton(aiPricingOptions ?? new AiPricingOptions());
        services.AddScoped<IAdminStatsService, AdminStatsService>();
        services.AddScoped<IAdminBillingStatsService, AdminBillingStatsService>();
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<IUserProfileService, UserProfileService>();
        services.AddScoped<IBillingService, BillingService>();
        services.AddScoped<ICreditService, CreditService>();
        services.AddScoped<IWordTranslationService, WordTranslationService>();
        services.AddScoped<IBillingCatalog, BillingCatalog>();
        services.AddScoped<IDuoService, DuoService>();
        services.AddScoped<IMaterialImportService, MaterialImportService>();
        services.AddScoped<ISubscriptionAdminService, SubscriptionAdminService>();
        services.AddScoped<IPromoCodeAdminService, PromoCodeAdminService>();
        services.AddScoped<ILearningSettingsProvider, LearningSettingsProvider>();

        services.AddSingleton(notificationOptions ?? new NotificationOptions());
        services.AddScoped<IStudyActivityService, StudyActivityService>();
        services.AddScoped<IMaterialDailyStatService, MaterialDailyStatService>();
        services.AddScoped<IMilestoneEvaluator, MilestoneEvaluator>();
        services.AddSingleton(materialHistoryOptions ?? new MaterialHistoryOptions());
        services.AddScoped<IMaterialHistoryService, MaterialHistoryService>();
        services.AddScoped<IShareCardService, ShareCardService>();
        services.AddScoped<IMaterialRecapService, MaterialRecapService>();
        services.AddSingleton(essaysOptions ?? new Application.Essays.EssaysOptions());
        services.AddScoped<IEssayService, EssayService>();
        services.AddScoped<IEssayPromptService, EssayPromptService>();
        services.AddScoped<IEssayPromptSeeder, Application.Essays.EssayPromptSeeder>();
        // Also run by an admin from the API, not only by Hangfire
        services.AddScoped<Application.Jobs.EssayNoteMigrationJob>();
        services.AddScoped<Application.Jobs.EssayNoteCleanupJob>();
        services.AddScoped<IEssaySubmissionService, EssaySubmissionService>();
        services.AddScoped<IEssayLearningService, EssayLearningService>();
        services.AddScoped<IEssayAudioService, EssayAudioService>();
        services.AddScoped<IEssayStatsService, EssayStatsService>();
        services.AddScoped<Application.Jobs.EssayReviewJob>();
        services.AddScoped<Application.Jobs.EssayAudioJob>();
        // Every card template in the assembly, like milestone rules: a new kind of card is a new class
        foreach (var template in typeof(IShareCardTemplate).Assembly.GetTypes()
                     .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IShareCardTemplate).IsAssignableFrom(t)))
        {
            services.AddSingleton(typeof(IShareCardTemplate), template);
        }
        // Every milestone rule in the assembly: a new kind is a new class, never a new line here
        foreach (var rule in typeof(IMilestoneRule).Assembly.GetTypes()
                     .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IMilestoneRule).IsAssignableFrom(t)))
        {
            services.AddSingleton(typeof(IMilestoneRule), rule);
        }
        services.AddScoped<IDeadlineService, DeadlineService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<INotificationGenerator, NotificationGenerator>();
        services.AddScoped<IFlashcardProgressRebuilder, FlashcardProgressRebuilder>();
        services.AddScoped<IQuestionReviewService, QuestionReviewService>();
        services.AddScoped<IUserTimeZoneProvider, UserTimeZoneProvider>();
        services.AddSingleton(reviewOptions ?? new ReviewOptions());
        services.AddScoped<IReviewService, ReviewService>();

        // Every algorithm is registered, configuration picks the current one
        services.AddSingleton(flashcardSchedulerOptions ?? new FlashcardSchedulerOptions());
        services.AddSingleton<IFlashcardScheduler, BasicFlashcardScheduler>();
        services.AddSingleton<IFlashcardScheduler, FsrsFlashcardScheduler>();
        services.AddSingleton<IFlashcardSchedulerProvider, FlashcardSchedulerProvider>();

        // AI rules live here, providers are registered by Infrastructure
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(aiOptions ?? new AiOptions());
        services.AddScoped<IAiClient, AiClient>();
        services.AddScoped<IAiService, AiService>();
        services.AddScoped<IAiUsageService, AiUsageService>();
        services.AddScoped<IAnswerSemanticGrader, AiAnswerGrader>();
        services.AddScoped<IQuestionGenerationService, QuestionGenerationService>();
        services.AddScoped<IDictionaryGenerationService, DictionaryGenerationService>();
        services.AddScoped<ISummaryGenerationService, SummaryGenerationService>();
        services.AddScoped<IMaterialGenerationService, MaterialGenerationService>();
        services.AddScoped<IMistakeExplanationService, MistakeExplanationService>();
        services.AddScoped<IEssayTopicService, EssayTopicService>();
        services.AddScoped<IEssayReviewer, AiEssayReviewer>();
        services.AddScoped<IWordExplanationService, WordExplanationService>();
        services.AddScoped<IPodcastService, PodcastService>();
        services.AddScoped<IVideoService, VideoService>();
        services.AddScoped<IWordLookupService, WordLookupService>();

        return services;
    }
}