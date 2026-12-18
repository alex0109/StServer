using Application.Interfaces;
using Microsoft.Extensions.DependencyInjection;

namespace Application.Stuart;

public static class StuartServiceCollection
{
    public static IServiceCollection AddStuart(this IServiceCollection services, StuartOptions? options = null)
    {
        options ??= new StuartOptions();
        services.AddSingleton(options);
        services.AddSingleton(new StuartPrompt(options));
        services.AddSingleton<StuartInFlight>();
        services.AddScoped<StuartContextBuilder>();
        services.AddScoped<IStuartChatService, StuartChatService>();
        services.AddScoped<IStuartAdminService, StuartAdminService>();
        services.AddScoped<IStuartInitiativeService, StuartInitiativeService>();
        services.AddScoped<StuartCleanupJob>();
        return services;
    }
}
