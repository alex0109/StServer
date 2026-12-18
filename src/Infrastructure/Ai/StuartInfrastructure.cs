using Application.Interfaces;
using Infrastructure.Caching;
using Infrastructure.Repositories;
using Microsoft.Extensions.DependencyInjection;

namespace Infrastructure.Ai;

public static class StuartInfrastructure
{
    // Needs AddAiProviders for the Anthropic key, model and HTTP client
    public static IServiceCollection AddStuartInfrastructure(this IServiceCollection services)
    {
        services.AddSingleton<IStuartModel, AnthropicStuartModel>();
        services.AddSingleton<IStuartConversationStore, StuartConversationStore>();
        services.AddScoped<IStuartRepository, StuartRepository>();
        return services;
    }
}
