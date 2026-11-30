using System.Text.Json;
using System.Text.Json.Serialization;

namespace Application.Essays;

// How review parts are kept in jsonb columns: camelCase, enums by name
public static class EssayJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    public static JsonDocument ToDocument<T>(T value) => JsonSerializer.SerializeToDocument(value, Options);

    // A part that no longer reads is shown as empty instead of failing the page
    public static List<T> ReadList<T>(JsonDocument? document)
    {
        if (document is null) return [];

        try
        {
            return document.Deserialize<List<T>>(Options) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
