using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Application.Ai.Text;

namespace Application.Essays;

// The plain text of an essay draft: paragraphs separated by line breaks, nothing else
public static class EssayText
{
    // Line breaks the same on every system; nothing else in the text is touched
    public static string Normalize(string? text) =>
        (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n');

    // The text of an essay note: one block per line, list items with "- ". Null when the stored document does not read
    public static string? FromNote(JsonDocument? textContent)
    {
        if (textContent is null) return string.Empty;
        var text = RichTextConverter.ToPlainText(textContent);
        // ToPlainText gives "" for a document it can't read; a document with real content must give text
        if (text.Length == 0 && HasText(textContent.RootElement)) return null;
        return Normalize(text);
    }

    // SHA-256 of the text in Unicode normal form C, so the same words typed differently hash the same
    public static string Hash(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Normalize(text).Normalize(NormalizationForm.FormC))));

    private static bool HasText(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().Any(p =>
            (p.NameEquals("text") && p.Value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(p.Value.GetString()))
            || HasText(p.Value)),
        JsonValueKind.Array => element.EnumerateArray().Any(HasText),
        _ => false,
    };
}
