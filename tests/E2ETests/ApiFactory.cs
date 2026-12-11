using Infrastructure.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using Testcontainers.PostgreSql;

namespace E2ETests;

public class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    // In ADMIN_USER_IDS for every test host
    public static readonly Guid AdminUserId = Guid.Parse("a11ce000-0000-4000-8000-000000000001");

    private readonly PostgreSqlContainer _db = new PostgreSqlBuilder("postgres:16-alpine")
        .Build();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        
        builder.UseEnvironment("Testing");
        // Material history is behind a flag; tests of the flag itself turn it off for their host
        builder.UseSetting("MaterialHistory:Enabled", "true");
        builder.UseSetting("MaterialHistory:CardsEnabled", "true");
        builder.UseSetting("Telegram:BotUsername", "studytracker_test_bot");
        // Onboarding is off by default; a test of the flag turns it off for its host
        builder.UseSetting("Onboarding:Enabled", "true");
        
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.AddDbContext<AppDbContext>(options =>
                options.UseNpgsql(_db.GetConnectionString()));

            // Never the real Bot API
            services.RemoveAll<Application.Interfaces.ITelegramClient>();
            services.AddSingleton<FakeTelegramClient>();
            services.AddSingleton<Application.Interfaces.ITelegramClient>(sp => sp.GetRequiredService<FakeTelegramClient>());

            services.AddAuthentication(TestAuthHandler.SchemeName)
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(
                    TestAuthHandler.SchemeName, _ => { });
        });
    }
    
    public HttpClient CreateAuthenticatedClient(Guid? userId = null)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add(
            TestAuthHandler.UserIdHeader,
            (userId ?? Guid.NewGuid()).ToString());
        return client;
    }
    
    // A paid plan for features only paid plans include, like sending materials to the library
    public async Task GrantPlanAsync(Guid userId, Domain.Utility.Subscription.SubscriptionTier tier)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.UserSubscriptions.Add(new Domain.Entities.UserSubscription
        {
            UserId = userId,
            Tier = tier,
            Provider = Domain.Utility.Subscription.SubscriptionProvider.Stripe,
            ProviderCustomerId = $"cus_{userId:N}",
            ProviderSubscriptionId = $"sub_{userId:N}",
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(30),
            CreatedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
    }

    public HttpClient CreateAdminClient(bool secondFactor = true)
    {
        var client = CreateAuthenticatedClient(AdminUserId);
        if (secondFactor)
            client.DefaultRequestHeaders.Add(TestAuthHandler.SecondFactorHeader, "1");
        return client;
    }

    public HttpClient CreateClientWithoutAuth()
    {
        return WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IConfigureOptions<AuthenticationOptions>>();

                services.AddAuthentication(options =>
                    {
                        options.DefaultAuthenticateScheme = "NoAuth";
                        options.DefaultChallengeScheme = "NoAuth";
                    })
                    .AddScheme<AuthenticationSchemeOptions, TestAuthHandler.NoAuthHandler>(
                        "NoAuth",
                        _ => { });
            });
        }).CreateClient();
    }

    public async ValueTask InitializeAsync()
    {
        await _db.StartAsync();
        
        Environment.SetEnvironmentVariable("DATABASE_URL", _db.GetConnectionString());
        Environment.SetEnvironmentVariable("SUPABASE_URL", "https://adpkgbqqwpzafwijluwx.supabase.co/auth/v1");
        Environment.SetEnvironmentVariable("ADMIN_USER_IDS", AdminUserId.ToString());

        using var scope = Services.CreateScope();
        var ctx = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await ctx.Database.MigrateAsync();
    }

    // The host goes first, it still holds connections to the database
    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _db.DisposeAsync();
    }
}