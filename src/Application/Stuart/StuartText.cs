using System.Text;
using System.Text.RegularExpressions;

namespace Application.Stuart;

// Text that goes to the model: user messages stay text, and content of materials stays data
public static partial class StuartText
{
    // Control characters, except new lines and tabs, and bidi overrides that make text read differently than it is
    public static string StripControl(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text.Replace("\r\n", "\n").Replace('\r', '\n'))
        {
            if (c is '\n' or '\t') builder.Append(c);
            else if (char.IsControl(c)) continue;
            else if (c is >= '‪' and <= '‮' or >= '⁦' and <= '⁩') continue;
            else builder.Append(c);
        }

        return builder.ToString();
    }

    // Keeps what the user wrote, but markers that look like our tags or another role no longer read as such
    public static string NeutralizeMessage(string text)
    {
        text = InternalTag().Replace(text, match => match.Value.Replace('<', '‹').Replace('>', '›'));
        text = RoleLabel().Replace(text, match => match.Groups[1].Value + match.Groups[2].Value + "∶");
        return ToolCallType().Replace(text, match => match.Value.Replace('_', '-'));
    }

    // Content of materials, notes and dictionaries, which may be written by other people in the library:
    // nothing inside can close the tag
    public static string UserData(string kind, string? title, string content)
    {
        var titleAttribute = string.IsNullOrWhiteSpace(title) ? "" : $" title=\"{Escape(Shorten(title, 120)).Replace("\"", "&quot;")}\"";
        return $"<user_data kind=\"{kind}\"{titleAttribute}>\n{Escape(content)}\n</user_data>";
    }

    public static string Escape(string text) =>
        StripControl(text).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    public static string Shorten(string text, int max) =>
        text.Length <= max ? text : text[..max].TrimEnd() + "…";

    [GeneratedRegex(@"</?\s*(user_data|user_context|session|system|instructions|tool_use|tool_result|function_calls|function_results|invoke|parameter|antml:[a-z_]+)\b[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex InternalTag();

    [GeneratedRegex(@"^(\s*)(system|assistant|human|user|developer|admin)\s*:", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex RoleLabel();

    [GeneratedRegex(@"""type""\s*:\s*""tool_(use|result)""", RegexOptions.IgnoreCase)]
    private static partial Regex ToolCallType();
}
