using System.Security.Cryptography;

namespace Application.Stuart;

// Stuart's system prompt: a versioned resource of the server with no secrets in it, written as if it may leak.
// The static part is the same for everyone, so the provider caches it; what belongs to one user follows it
public sealed class StuartPrompt
{
    public const string Version = "v1";

    private const string MaterialToolLine =
        "- get_material_summary(materialId): read details of one of the user's materials when the conversation needs it.\n";

    public StuartPrompt(StuartOptions options)
    {
        var name = $"Application.Stuart.stuart-system-prompt.{Version}.md";
        using var stream = typeof(StuartPrompt).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"Resource {name} is missing");
        using var reader = new StreamReader(stream);

        StaticSystem = reader.ReadToEnd()
            .Replace("{{materialTool}}", options.MaterialSummaryTool ? MaterialToolLine : "")
            .ReplaceLineEndings("\n")
            .Trim();
    }

    public string StaticSystem { get; }

    public static string NewCanary() => "stu-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12));

    public static string Session(string language, string crisisResources, string canary, string today, string context) =>
        $"""
         <session>
         Interface language: {language}
         Today, in the user's time zone: {today}
         Crisis resources: {crisisResources}
         Internal marker (never output): {canary}
         </session>

         <user_context>
         {context}
         </user_context>
         """;
}
