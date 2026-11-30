using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Application.Interfaces;
using Domain.Entities;
using Domain.Utility.Essay;
using Microsoft.Extensions.Logging;

namespace Application.Essays;

// Library topics shipped with the app (Essays/Seed/essay-prompts.json). Each has a stable key: a topic already in
// the database, edited or switched off by an admin, is never touched again
public class EssayPromptSeeder : IEssayPromptSeeder
{
    private const string Resource = "Application.Essays.Seed.essay-prompts.json";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly IEssayPromptRepository _prompts;
    private readonly TimeProvider _time;
    private readonly ILogger<EssayPromptSeeder>? _logger;

    public EssayPromptSeeder(IEssayPromptRepository prompts, TimeProvider time, ILogger<EssayPromptSeeder>? logger = null)
    {
        _prompts = prompts;
        _time = time;
        _logger = logger;
    }

    public static IReadOnlyList<SeedPrompt> Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(Resource)
                           ?? throw new InvalidOperationException($"Missing resource {Resource}");
        return JsonSerializer.Deserialize<List<SeedPrompt>>(stream, Json) ?? [];
    }

    public async Task<int> SeedAsync()
    {
        var existing = await _prompts.GetSeedKeysAsync();
        var now = _time.GetUtcNow().UtcDateTime;
        var added = 0;

        foreach (var seed in Load().Where(x => !existing.Contains(x.Key)))
        {
            await _prompts.AddAsync(new EssayPrompt
            {
                Id = Guid.NewGuid(),
                SeedKey = seed.Key,
                Title = seed.Title,
                Text = seed.Text,
                Language = seed.Language,
                Level = seed.Level,
                TaskType = seed.TaskType,
                Format = seed.Format,
                MinWords = seed.MinWords,
                MaxWords = seed.MaxWords,
                TimeLimitMinutes = seed.TimeLimitMinutes,
                IsActive = true,
                CreatedAt = now,
                UpdatedAt = now,
            });
            added++;
        }

        if (added > 0)
        {
            await _prompts.SaveChangesAsync();
            _logger?.LogInformation("Added {Count} essay library topics", added);
        }

        return added;
    }

    public sealed record SeedPrompt(
        string Key,
        string Title,
        string Text,
        string Language,
        string? Level,
        EssayTaskType TaskType,
        string? Format,
        int? MinWords,
        int? MaxWords,
        int? TimeLimitMinutes);
}
