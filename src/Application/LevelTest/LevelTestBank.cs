using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Application.LevelTest;

public enum LevelTestSkill
{
    Grammar,
    Vocabulary,
    Reading,
}

// Names of a topic in the interface languages, keyed by code ("uk", "en-GB", "nb")
public sealed record LevelTestTopic(string Key, IReadOnlyDictionary<string, string> Names);

// One multiple-choice question. Options are in the bank's order with the right one at Answer; attempts shuffle them
public sealed record LevelTestItem(
    string Id, string Level, LevelTestSkill Skill, string Topic, string? Text, string Stem, IReadOnlyList<string> Options,
    int Answer);

public sealed record LevelTestWritingTask(string Level, string Task);

// The question bank of one language, built from library-content/level-test by build.py and shipped in the assembly
public sealed class LevelTestBank
{
    public required string Language { get; init; }
    public required string Version { get; init; }
    public required IReadOnlyList<LevelTestTopic> Topics { get; init; }
    public required IReadOnlyList<LevelTestItem> Items { get; init; }
    public required IReadOnlyList<LevelTestWritingTask> Writing { get; init; }

    private Dictionary<string, LevelTestItem>? _byId;
    private Dictionary<string, LevelTestTopic>? _topics;

    public LevelTestItem? Find(string? id) =>
        id is not null && (_byId ??= Items.ToDictionary(x => x.Id)).TryGetValue(id, out var item) ? item : null;

    public LevelTestTopic? Topic(string key) =>
        (_topics ??= Topics.ToDictionary(x => x.Key)).TryGetValue(key, out var topic) ? topic : null;
}

// Every bank in the assembly, read once. A bank that breaks a rule fails the start, not a test someone is taking
public sealed class LevelTestBanks
{
    private const string Prefix = "Application.LevelTest.Bank.";
    private const int MaxStem = 300;
    private const int MaxOption = 160;
    private const int MaxText = 1400;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    private readonly Dictionary<string, LevelTestBank> _banks;

    public LevelTestBanks() : this(LoadEmbedded())
    {
    }

    // Private, so the container never picks it: it would hand in an empty list of banks
    private LevelTestBanks(IEnumerable<LevelTestBank> banks)
    {
        _banks = banks.ToDictionary(x => x.Language, StringComparer.Ordinal);
        foreach (var bank in _banks.Values) Validate(bank);
    }

    // Other banks than the shipped ones, for tests
    public static LevelTestBanks From(IEnumerable<LevelTestBank> banks) => new(banks);

    // Language codes with a bank, in a stable order
    public IReadOnlyList<string> Languages => _banks.Keys.Order(StringComparer.Ordinal).ToList();

    public LevelTestBank? Get(string? language) =>
        language is not null && _banks.TryGetValue(language, out var bank) ? bank : null;

    public static LevelTestBank Parse(Stream stream) =>
        JsonSerializer.Deserialize<LevelTestBank>(stream, Json) ?? throw new InvalidOperationException("Empty level test bank");

    private static IEnumerable<LevelTestBank> LoadEmbedded()
    {
        var assembly = Assembly.GetExecutingAssembly();
        foreach (var name in assembly.GetManifestResourceNames().Where(x => x.StartsWith(Prefix) && x.EndsWith(".json")))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            yield return Parse(stream);
        }
    }

    private static void Validate(LevelTestBank bank)
    {
        void Fail(string message) => throw new InvalidOperationException($"Level test bank {bank.Language}: {message}");

        if (!Profile.ProfileLanguages.Explanation.ContainsKey(bank.Language)) Fail("unknown language");
        if (bank.Items.Select(x => x.Id).Distinct().Count() != bank.Items.Count) Fail("repeated item ids");
        var topics = bank.Topics.Select(x => x.Key).ToHashSet();
        foreach (var item in bank.Items)
        {
            if (LevelScale.Index(item.Level) < 0) Fail($"{item.Id}: unknown level");
            if (!topics.Contains(item.Topic)) Fail($"{item.Id}: unknown topic");
            if (item.Options.Count is < 3 or > 4 || item.Answer < 0 || item.Answer >= item.Options.Count) Fail($"{item.Id}: options");
            if (item.Stem.Length > MaxStem || item.Options.Any(o => o.Length > MaxOption) || item.Text?.Length > MaxText)
                Fail($"{item.Id}: too long");
        }
        foreach (var level in LevelScale.Levels)
            if (bank.Items.Count(x => x.Level == level) < LevelTestEngine.MaxItems / 2) Fail($"too few items at {level}");
    }
}
