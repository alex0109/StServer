using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Infrastructure.Data;
using Api.Endpoints;
using System.Text.Json.Serialization;
using Hangfire;
using Hangfire.PostgreSql;
using System.Security.Claims;
using System.IO.Compression;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.AspNetCore.RateLimiting;
using Api.Common;
using Api.Middleware;
using Application;
using Application.Admin;
using Application.Ai;
using Application.Ai.Pricing;
using Application.Email;
using Application.Notifications;
using Application.Review;
using Application.Limits;
using Application.Interfaces;
using Application.Jobs;
using Application.MaterialHistory;
using Application.Schedulers;
using Infrastructure;
using Infrastructure.Ai;
using Prometheus;

var builder = WebApplication.CreateBuilder(args);

// Before any metric exists: the old event counters only repeat the meters and add internal QUIC noise.
// Of the .NET meters only those worth a chart are published, next to our own
Metrics.SuppressDefaultMetrics(new SuppressDefaultMetricOptions { SuppressEventCounters = true, SuppressDebugMetrics = true });
Metrics.ConfigureMeterAdapter(options => options.InstrumentFilterPredicate = instrument =>
    MetricsAccess.PublishedMeters.Contains(instrument.Meter.Name));
// The adapter starts listening on the first collection; counts made before it would be lost
await Metrics.DefaultRegistry.CollectAndExportAsTextAsync(Stream.Null);

if (builder.Environment.IsDevelopment())
{
    DotNetEnv.Env.Load();
    
    Console.WriteLine(Environment.GetEnvironmentVariable("JWKS_URL"));
}

var supabaseUrl = Environment.GetEnvironmentVariable("SUPABASE_URL") ?? throw new Exception("SUPABASE_URL missing");
var tokenIssuer = $"{supabaseUrl}/auth/v1";

// Signing keys come from Supabase's JWKS and are re-read while the app runs (tests sign nothing)
var signingKeys = builder.Environment.EnvironmentName == "Testing"
    ? null
    : SupabaseSigningKeys.Manager(
        Environment.GetEnvironmentVariable("JWKS_URL") ?? throw new Exception("JWKS_URL missing"),
        tokenIssuer);

// Fails the start as before when the keys can't be read, and warms the cache for the first request
if (signingKeys is not null) await signingKeys.GetConfigurationAsync(CancellationToken.None);

// Kestrel's default of 30 MB per request let one account post huge documents; endpoints that need
// more (notes with drawings, materials, admin imports) raise it for themselves
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = RequestLimits.DefaultBodyBytes);
builder.Services.Configure<IISServerOptions>(options => options.MaxRequestBodySize = RequestLimits.DefaultBodyBytes);

var allowedOrigins =
    builder.Configuration
        .GetSection("Cors:AllowedOrigins")
        .Get<string[]>() ?? [];

builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowFrontend", policy =>
    {
        policy
            .WithOrigins(allowedOrigins!)
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        // Keys from the manager: refreshed every hour, and early when a token names an unknown key
        options.ConfigurationManager = signingKeys;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKeys = signingKeys is null ? [] : null,
            // Supabase signs with ES256 or RS256 keys; anything else (HS256 with a guessed secret,
            // "none") is refused before a key is even looked at
            ValidAlgorithms = SupabaseSigningKeys.Algorithms,
            ValidateAudience = true,
            ValidAudience = "authenticated",
            ValidateIssuer = true,
            ValidIssuer = tokenIssuer,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero
        };

        // A token issued before the account was deleted is still signed and fresh, but its user is gone
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = context =>
            {
                var sub = context.Principal?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                // Supabase ids are GUIDs; any other subject is no user of the app, and is refused here instead of failing later
                if (!Guid.TryParse(sub, out var userId))
                {
                    context.Fail("No user id in the token");
                }
                else if (context.HttpContext.RequestServices.GetRequiredService<IDeletedAccounts>().Contains(userId))
                {
                    context.Fail("Account deleted");
                }

                return Task.CompletedTask;
            },
        };
    });

builder.Services.AddAuthorization();
// The admin panel: listed accounts with a second factor only
builder.Services.AddAdminAccess();

builder.Services.AddHttpContextAccessor();

builder.Services.AddScoped<IUserContext, UserContext>();
builder.Services.AddScoped<IAiCreditConsent, AiCreditConsent>();

if (builder.Environment.IsEnvironment("Testing"))
{
    builder.Services.AddSingleton<IAccountJobs, NoAccountJobs>();
    builder.Services.AddSingleton<IBillingJobs, NoBillingJobs>();
    builder.Services.AddSingleton<IPodcastJobs, NoPodcastJobs>();
    builder.Services.AddSingleton<IEssayJobs, NoEssayJobs>();
    builder.Services.AddSingleton<IEssayAudioJobs, NoEssayAudioJobs>();
    builder.Services.AddSingleton<ICopySyncJobs, NoCopySyncJobs>();
    builder.Services.AddScoped<ITelegramJobs, InlineTelegramJobs>();
}
else
{
    builder.Services.AddScoped<IAccountJobs, HangfireAccountJobs>();
    builder.Services.AddScoped<IBillingJobs, HangfireBillingJobs>();
    builder.Services.AddScoped<IPodcastJobs, HangfirePodcastJobs>();
    builder.Services.AddScoped<IEssayJobs, HangfireEssayJobs>();
    builder.Services.AddScoped<IEssayAudioJobs, HangfireEssayAudioJobs>();
    builder.Services.AddScoped<ICopySyncJobs, HangfireCopySyncJobs>();
    builder.Services.AddScoped<ITelegramJobs, HangfireTelegramJobs>();
}

builder.Services.AddInfrastructure();
builder.Services.AddApplication(
    builder.Configuration
        .GetSection(FlashcardSchedulerOptions.SectionName)
        .Get<FlashcardSchedulerOptions>(),
    builder.Configuration
        .GetSection(AiOptions.SectionName)
        .Get<AiOptions>(),
    builder.Configuration
        .GetSection(EmailOptions.SectionName)
        .Get<EmailOptions>(),
    builder.Configuration
        .GetSection(NotificationOptions.SectionName)
        .Get<NotificationOptions>(),
    builder.Configuration
        .GetSection(AiPricingOptions.SectionName)
        .Get<AiPricingOptions>(),
    builder.Configuration
        .GetSection(ReviewOptions.SectionName)
        .Get<ReviewOptions>(),
    builder.Configuration
        .GetSection(ContentLimitsOptions.SectionName)
        .Get<ContentLimitsOptions>(),
    builder.Configuration
        .GetSection(PricingOptions.SectionName)
        .Get<PricingOptions>(),
    builder.Configuration
        .GetSection(MaterialHistoryOptions.SectionName)
        .Get<MaterialHistoryOptions>(),
    builder.Configuration
        .GetSection(Application.Essays.EssaysOptions.SectionName)
        .Get<Application.Essays.EssaysOptions>(),
    builder.Configuration
        .GetSection(Application.Sync.CopySyncOptions.SectionName)
        .Get<Application.Sync.CopySyncOptions>(),
    builder.Configuration
        .GetSection(Application.Telegram.TelegramOptions.SectionName)
        .Get<Application.Telegram.TelegramOptions>(),
    builder.Configuration
        .GetSection(Application.Groups.GroupsOptions.SectionName)
        .Get<Application.Groups.GroupsOptions>(),
    builder.Configuration
        .GetSection(Application.Evaluators.WordTypingOptions.SectionName)
        .Get<Application.Evaluators.WordTypingOptions>(),
    builder.Configuration
        .GetSection(Application.Onboarding.OnboardingOptions.SectionName)
        .Get<Application.Onboarding.OnboardingOptions>(),
    builder.Configuration
        .GetSection(Application.WordExercises.WordExercisesOptions.SectionName)
        .Get<Application.WordExercises.WordExercisesOptions>());

// Local development only: a webhook needs a public address
if (!builder.Environment.IsEnvironment("Testing")
    && builder.Configuration.GetValue<bool>($"{Application.Telegram.TelegramOptions.SectionName}:UsePolling"))
{
    builder.Services.AddHostedService<TelegramPolling>();
}
// Deployed servers point the bot's webhook at themselves. Never locally: the local .env may hold the same bot,
// and its webhook would take the updates away from the deployed server
else if (!builder.Environment.IsEnvironment("Testing") && !builder.Environment.IsDevelopment())
{
    builder.Services.AddHostedService<TelegramWebhookRegistration>();
}

// Models and endpoints come from configuration, API keys only from environment variables
builder.Services.AddAiProviders(options =>
    builder.Configuration.GetSection(AiProvidersOptions.SectionName).Bind(options));

// Stuart, the study companion chat: Anthropic only, conversations in memory
builder.Services.AddStuartInfrastructure();
Application.Stuart.StuartServiceCollection.AddStuart(
    builder.Services,
    builder.Configuration
        .GetSection(Application.Stuart.StuartOptions.SectionName)
        .Get<Application.Stuart.StuartOptions>());

builder.Services.Configure<Microsoft.AspNetCore.Http.Json.JsonOptions>(options =>
{
    options.SerializerOptions.PropertyNameCaseInsensitive = true;
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

String? connectionString = Environment.GetEnvironmentVariable("DATABASE_URL") ?? throw new Exception("DATABASE_URL missing");

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(connectionString));

if (!builder.Environment.IsEnvironment("Testing"))
{
    builder.Services.AddHangfire(config =>
    {
        config.UsePostgreSqlStorage(options => options.UseNpgsqlConnection(connectionString));
    });

    builder.Services.AddHangfireServer();
}

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

    // Separate window for every user, requests without a user are limited by IP
    options.AddPolicy("api", httpContext =>
    {
        var userId = httpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var partitionKey = userId is not null
            ? $"user:{userId}"
            : $"ip:{httpContext.Connection.RemoteIpAddress}";

        return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
        {
            Window = TimeSpan.FromMinutes(1),
            PermitLimit = 100,
        });
    });

    // AI requests cost money and some run for minutes: a tighter window than "api", and at most a few at
    // once per user (a few more wait their turn instead of failing, e.g. translations while typing)
    options.AddPolicy("ai", httpContext =>
    {
        var userId = httpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var partitionKey = userId is not null
            ? $"user:{userId}"
            : $"ip:{httpContext.Connection.RemoteIpAddress}";

        return RateLimitPartition.Get(partitionKey, _ => RateLimiter.CreateChained(
            new ConcurrencyLimiter(new ConcurrencyLimiterOptions
            {
                PermitLimit = 3,
                QueueLimit = 6,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            }),
            new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions
            {
                Window = TimeSpan.FromMinutes(1),
                PermitLimit = 30,
            })));
    });

    // Export builds a whole archive, deletion is once in a lifetime: both get tight windows of their own
    options.AddPolicy("account-export", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            $"user:{httpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? httpContext.Connection.RemoteIpAddress?.ToString()}",
            _ => new FixedWindowRateLimiterOptions { Window = TimeSpan.FromMinutes(10), PermitLimit = 3 }));

    options.AddPolicy("account-delete", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            $"user:{httpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? httpContext.Connection.RemoteIpAddress?.ToString()}",
            _ => new FixedWindowRateLimiterOptions { Window = TimeSpan.FromHours(1), PermitLimit = 5 }));

    // Every import makes the server fetch a page from the internet
    options.AddPolicy("import", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            $"user:{httpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? httpContext.Connection.RemoteIpAddress?.ToString()}",
            _ => new FixedWindowRateLimiterOptions { Window = TimeSpan.FromHours(1), PermitLimit = 10 }));

    // Payment providers retry and send bursts, but never hundreds a minute from one address
    // Group invites: a token can't be guessed by trying, from one address or one account
    options.AddPolicy("invites", httpContext =>
    {
        var userId = httpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return RateLimitPartition.GetFixedWindowLimiter(
            userId is not null ? $"user:{userId}" : $"ip:{httpContext.Connection.RemoteIpAddress}",
            _ => new FixedWindowRateLimiterOptions { Window = TimeSpan.FromMinutes(1), PermitLimit = 30 });
    });

    // Stuart's replies: a minute window against bursts and a day window against slow drains, per account
    options.AddPolicy("stuart", httpContext =>
    {
        var userId = httpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return RateLimitPartition.Get(
            userId is not null ? $"user:{userId}" : $"ip:{httpContext.Connection.RemoteIpAddress}",
            _ => RateLimiter.CreateChained(
                new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions { Window = TimeSpan.FromMinutes(1), PermitLimit = 10 }),
                new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions { Window = TimeSpan.FromDays(1), PermitLimit = 300 })));
    });

    options.AddPolicy("webhook", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            $"ip:{httpContext.Connection.RemoteIpAddress}",
            _ => new FixedWindowRateLimiterOptions { Window = TimeSpan.FromMinutes(1), PermitLimit = 120 }));

    // Feedback can be sent without an account, so it has its own small window
    // Public share cards: opened by anyone with a link, and by link previews of messengers
    options.AddPolicy("public-card", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            $"ip:{httpContext.Connection.RemoteIpAddress}",
            _ => new FixedWindowRateLimiterOptions { Window = TimeSpan.FromMinutes(1), PermitLimit = 60 }));

    // Level tests can be started without an account: every start is a row, so a few an hour are plenty
    options.AddPolicy("level-test", httpContext =>
    {
        var userId = httpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        return RateLimitPartition.GetFixedWindowLimiter(
            userId is not null ? $"user:{userId}" : $"ip:{httpContext.Connection.RemoteIpAddress}",
            _ => new FixedWindowRateLimiterOptions { Window = TimeSpan.FromHours(1), PermitLimit = 20 });
    });

    options.AddPolicy("feedback", httpContext =>
    {
        var userId = httpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        var partitionKey = userId is not null
            ? $"user:{userId}"
            : $"ip:{httpContext.Connection.RemoteIpAddress}";

        return RateLimitPartition.GetFixedWindowLimiter(partitionKey, _ => new FixedWindowRateLimiterOptions
        {
            Window = TimeSpan.FromMinutes(10),
            PermitLimit = 3,
        });
    });
});

// Lists of materials, words and questions are JSON that compresses several times over
builder.Services.AddResponseCompression(options =>
{
    options.EnableForHttps = true;
    options.Providers.Add<BrotliCompressionProvider>();
    options.Providers.Add<GzipCompressionProvider>();
});
builder.Services.Configure<BrotliCompressionProviderOptions>(options => options.Level = CompressionLevel.Fastest);
builder.Services.Configure<GzipCompressionProviderOptions>(options => options.Level = CompressionLevel.Fastest);

builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();

var app = builder.Build();

// Margin guardrail: a pricing config that loses money is logged as critical at every start
var pricingViolations = PricingValidator.Validate(app.Services.GetRequiredService<PricingOptions>());
if (pricingViolations.Count > 0)
{
    app.Logger.LogCritical("AI pricing loses money: {Violations}", string.Join("; ", pricingViolations));
}

// Shows at start which AI providers can answer, a missing key or model is the usual reason for "AI unavailable"
app.Logger.LogInformation(
    "AI providers: {Providers}",
    string.Join(", ", app.Services.GetServices<IAiProvider>()
        .Select(x => $"{x.Name} {(x.IsConfigured ? "on" : "off (needs API key and model)")}")));

// The schema follows the code on every deploy: pending migrations run before anything reads the
// database (the start jobs below did and failed). EF holds a lock, so two instances never migrate
// at once. Tests build their own database
if (!app.Environment.IsEnvironment("Testing"))
{
    using var migrationScope = app.Services.CreateScope();
    var database = migrationScope.ServiceProvider.GetRequiredService<AppDbContext>().Database;
    var pending = (await database.GetPendingMigrationsAsync()).ToList();
    if (pending.Count > 0)
    {
        app.Logger.LogInformation("Applying {Count} database migrations: {Migrations}", pending.Count, string.Join(", ", pending));
        // Data moves in older migrations may take longer than a normal query
        database.SetCommandTimeout(TimeSpan.FromMinutes(5));
        await database.MigrateAsync();
        app.Logger.LogInformation("Database schema is up to date");
    }
}

// Library topics for essays shipped with the app: the missing ones are added, edited ones are never touched
if (!app.Environment.IsEnvironment("Testing"))
{
    using var seedScope = app.Services.CreateScope();
    try
    {
        await seedScope.ServiceProvider.GetRequiredService<IEssayPromptSeeder>().SeedAsync();
    }
    catch (DbUpdateException exception)
    {
        // Another instance seeded at the same moment; the unique key kept one copy
        app.Logger.LogWarning(exception, "Essay topics were seeded by another instance");
    }
}

app.UseResponseCompression();

app.UseExceptionHandler();

// Request counts and durations per route for Prometheus; /metrics itself needs METRICS_TOKEN
app.UseMetricsAccess(MetricsAccess.Token());
app.UseHttpMetrics();

app.UseCors("AllowFrontend");

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseAuthentication();
app.UseAuthorization();

// A user's cached reads are dropped by any change they make, before the response leaves,
// so the next request already sees it
app.Use(async (context, next) =>
{
    var method = context.Request.Method;
    if (!HttpMethods.IsGet(method) && !HttpMethods.IsHead(method) && !HttpMethods.IsOptions(method))
    {
        context.Response.OnStarting(() =>
        {
            var sub = context.User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (context.Response.StatusCode < 400 && Guid.TryParse(sub, out var userId))
            {
                context.RequestServices.GetRequiredService<IUserReadCache>().Invalidate(userId);
            }

            return Task.CompletedTask;
        });
    }

    await next();
});

app.UseRateLimiter();

app.MapGet("/", () => Results.Ok(new
{
    Status = "OK",
    Name = "StServer",
    Environment = app.Environment.EnvironmentName
}));

app.MapMaterialEndpoints();
app.MapQuestionEndpoints();
app.MapAssessmentEndpoints();
app.MapAttemptEndpoints();
app.MapTagEndpoints();
app.MapStatisticsEndpoints();
app.MapNoteEndpoints();
app.MapDictionaryEndpoints();
app.MapFlashcardEndpoints();
app.MapMaterialShareEndpoints();
app.MapLimitEndpoints();
app.MapAiEndpoints();
app.MapFeedbackEndpoints();
app.MapNotificationEndpoints();
app.MapTelegramEndpoints();
app.MapGroupEndpoints();
app.MapOnboardingEndpoints();
app.MapWordExerciseEndpoints();
app.MapSentenceDrillEndpoints();
app.MapLibraryEndpoints();
app.MapReviewEndpoints();
app.MapAdminEndpoints();
app.MapAccountEndpoints();
app.MapMetrics(MetricsAccess.Path);
app.MapProfileEndpoints();
app.MapBillingEndpoints();
app.MapCreditEndpoints();
app.MapMaterialHistoryEndpoints();
app.MapShareCardEndpoints();
app.MapEssayEndpoints();
app.MapLevelTestEndpoints();
app.MapStuartEndpoints();

if (!app.Environment.IsEnvironment("Testing"))
{
    if (app.Environment.IsDevelopment())
    {
        app.UseHangfireDashboard();
    }

    using (var scope = app.Services.CreateScope())
    {
        var recurringJobManager =
            scope.ServiceProvider.GetRequiredService<IRecurringJobManager>();

        recurringJobManager.AddOrUpdate<AttemptCleanupJob>(
            "cleanup-attempts",
            x => x.Cleanup(),
            Cron.Daily);

        recurringJobManager.AddOrUpdate<LevelTestCleanupJob>(
            "cleanup-level-tests",
            x => x.Cleanup(),
            Cron.Daily(4, 45));

        recurringJobManager.AddOrUpdate<FlashcardRescheduleJob>(
            "reschedule-flashcards",
            x => x.RescheduleOutdated(),
            Cron.Daily);

        // Run once on start as well, so cards move to a newly configured algorithm right away
        recurringJobManager.Trigger("reschedule-flashcards");

        recurringJobManager.AddOrUpdate<QuestionReviewJob>(
            "question-reviews",
            x => x.Run(),
            Cron.Daily(2, 30));

        // On start too: past attempts get their reviews without waiting for the night
        recurringJobManager.Trigger("question-reviews");

        // Material history from what was stored before the activity log: only on start, the log
        // is complete from then on; a second run adds nothing
        recurringJobManager.AddOrUpdate<MaterialActivityBackfillJob>(
            "material-activity-backfill",
            x => x.Run(),
            Cron.Never());
        recurringJobManager.Trigger("material-activity-backfill");

        // Daily stats of materials; "today" is computed live, so a quarter of an hour behind is fine
        recurringJobManager.AddOrUpdate<MaterialDailyStatJob>(
            "material-daily-stats",
            x => x.Run(),
            "*/15 * * * *");
        recurringJobManager.AddOrUpdate<MaterialDailyStatJob>(
            "material-daily-stats-nightly",
            x => x.RunNightly(),
            Cron.Daily(3, 45));

        // Essay notes move into the essays section: on start, and nightly for notes written while it is off
        recurringJobManager.AddOrUpdate<EssayNoteMigrationJob>(
            "essay-notes-migration",
            x => x.Run(),
            Cron.Daily(4, 15));
        recurringJobManager.Trigger("essay-notes-migration");

        // Locked library copies that an update run missed
        recurringJobManager.AddOrUpdate<CopySyncJob>(
            "copy-sync-catch-up",
            x => x.CatchUp(),
            scope.ServiceProvider.GetRequiredService<Application.Sync.CopySyncOptions>().CatchUpCron);

        // Reviews a lost process left pending become failed, so their drafts can be sent again
        recurringJobManager.AddOrUpdate<EssayReviewJob>(
            "essay-reviews-sweep",
            x => x.Sweep(),
            "*/10 * * * *");

        recurringJobManager.AddOrUpdate<AiMarginWatchJob>(
            "ai-margin-watch",
            x => x.Check(),
            Cron.Hourly);
        recurringJobManager.AddOrUpdate<AiUsageCleanupJob>(
            "cleanup-ai-usage",
            x => x.Cleanup(),
            // A stuck reservation holds quota or credits: they come back within 20 minutes
            "*/10 * * * *");

        // Reminders and digests: every user at their own local hour
        recurringJobManager.AddOrUpdate<NotificationJob>(
            "notifications",
            x => x.Run(),
            Cron.Hourly(5));

        // Telegram: what the reminder job queued, retries after failures and pauses; old update ids and links
        // Copies of group members follow what the owner changed in their material
        recurringJobManager.AddOrUpdate<StudyGroupJob>(
            "group-sources",
            x => x.SyncSources(),
            "*/5 * * * *");

        // Every group's finished day, written once; groups live in different time zones
        recurringJobManager.AddOrUpdate<StudyGroupJob>(
            "group-days",
            x => x.CloseDays(),
            Cron.Hourly(20));

        recurringJobManager.AddOrUpdate<TelegramJob>(
            "telegram-delivery",
            x => x.Deliver(),
            Cron.Minutely());
        recurringJobManager.AddOrUpdate<TelegramJob>(
            "telegram-cleanup",
            x => x.Cleanup(),
            Cron.Daily(4, 40));

        recurringJobManager.AddOrUpdate<FlashcardSessionCleanupJob>(
            "cleanup-flashcard-sessions",
            x => x.Cleanup(),
            Cron.Daily(3));

        recurringJobManager.AddOrUpdate<DeletedQuestionsPurgeJob>(
            "purge-deleted-questions",
            x => x.Purge(),
            Cron.Daily(3, 30));

        recurringJobManager.AddOrUpdate<NotificationCleanupJob>(
            "cleanup-notifications",
            x => x.Cleanup(),
            Cron.Daily(4));

        // Stuart's security events are kept 90 days
        recurringJobManager.AddOrUpdate<Application.Stuart.StuartCleanupJob>(
            "cleanup-stuart-events",
            x => x.Cleanup(),
            Cron.Daily(4, 15));

        recurringJobManager.AddOrUpdate<FeedbackLogCleanupJob>(
            "cleanup-feedback-log",
            x => x.Cleanup(),
            Cron.Daily(4, 30));

        recurringJobManager.AddOrUpdate<AiUsageRollupJob>(
            "rollup-ai-usage",
            x => x.RollUp(),
            Cron.Monthly(1, 4));
    }
}

app.Run();

public partial class Program { }
