using System.Globalization;
using System.Text;
using Domain.Utility.Essay;

namespace Application.Essays;

// A fragment the model says it corrected, with the text around it when it gave some
public sealed record AnchorRequest(string Original, string? ContextBefore = null, string? ContextAfter = null);

// Where a fragment is in the text: UTF-16 code units, End exclusive, the same as JavaScript string indices
public readonly record struct TextAnchor(int Start, int End)
{
    public int Length => End - Start;

    public bool Overlaps(TextAnchor other) => Start < other.End && other.Start < End;
}

// Finds corrected fragments in the draft. Offsets from a model are never trusted: it returns the fragment, and the
// server looks for it. First as written, then ignoring case, Unicode form, quote style and runs of spaces. When a
// fragment occurs more than once, the text around it decides, then the reading order
public static class CorrectionAnchoring
{
    public static IReadOnlyList<TextAnchor?> Locate(string text, IReadOnlyList<AnchorRequest> requests)
    {
        var normalized = NormalizedText.Of(text);
        var result = new List<TextAnchor?>(requests.Count);
        // Corrections come in reading order: among equal choices, the next one after the previous correction wins
        var cursor = 0;

        foreach (var request in requests)
        {
            var candidates = Exact(text, request.Original);
            if (candidates.Count == 0) candidates = normalized.FindAll(request.Original);

            if (candidates.Count == 0)
            {
                result.Add(null);
                continue;
            }

            var chosen = Choose(text, candidates, request, cursor);
            result.Add(chosen);
            cursor = chosen.End;
        }

        return result;
    }

    // Which corrections stay when some overlap: the earlier one, then the longer, then the more severe, then the
    // model's order. The same input always keeps the same corrections
    public static IReadOnlySet<int> KeepNonOverlapping(IReadOnlyList<(TextAnchor? Anchor, EssayCorrectionSeverity Severity)> corrections)
    {
        var ordered = corrections
            .Select((x, index) => (x.Anchor, x.Severity, Index: index))
            .Where(x => x.Anchor is not null)
            .OrderBy(x => x.Anchor!.Value.Start)
            .ThenByDescending(x => x.Anchor!.Value.Length)
            .ThenByDescending(x => x.Severity)
            .ThenBy(x => x.Index);

        var kept = new HashSet<int>();
        var keptAnchors = new List<TextAnchor>();
        foreach (var (anchor, _, index) in ordered)
        {
            if (keptAnchors.Any(x => x.Overlaps(anchor!.Value))) continue;
            kept.Add(index);
            keptAnchors.Add(anchor!.Value);
        }

        return kept;
    }

    private static List<TextAnchor> Exact(string text, string fragment)
    {
        var found = new List<TextAnchor>();
        if (fragment.Length == 0) return found;

        var at = text.IndexOf(fragment, StringComparison.Ordinal);
        while (at >= 0)
        {
            found.Add(new TextAnchor(at, at + fragment.Length));
            at = text.IndexOf(fragment, at + 1, StringComparison.Ordinal);
        }

        return found;
    }

    private static TextAnchor Choose(string text, List<TextAnchor> candidates, AnchorRequest request, int cursor)
    {
        if (candidates.Count == 1) return candidates[0];

        var hasContext = !string.IsNullOrWhiteSpace(request.ContextBefore) || !string.IsNullOrWhiteSpace(request.ContextAfter);
        if (hasContext)
        {
            var scored = candidates
                .Select(x => (Anchor: x, Score: ContextScore(text, x, request)))
                .ToList();
            var best = scored.Max(x => x.Score);
            if (best > 0) candidates = scored.Where(x => x.Score == best).Select(x => x.Anchor).ToList();
        }

        return candidates.FirstOrDefault(x => x.Start >= cursor, candidates[0]);
    }

    // How many characters of the given context match the text right before and after the fragment
    private static int ContextScore(string text, TextAnchor anchor, AnchorRequest request)
    {
        var score = 0;

        if (!string.IsNullOrEmpty(request.ContextBefore))
        {
            var before = NormalizedText.Simple(text[..anchor.Start]);
            var given = NormalizedText.Simple(request.ContextBefore);
            score += CommonSuffix(before, given);
        }

        if (!string.IsNullOrEmpty(request.ContextAfter))
        {
            var after = NormalizedText.Simple(text[anchor.End..]);
            var given = NormalizedText.Simple(request.ContextAfter);
            score += CommonPrefix(after, given);
        }

        return score;
    }

    private static int CommonPrefix(string a, string b)
    {
        var n = 0;
        while (n < a.Length && n < b.Length && a[n] == b[n]) n++;
        return n;
    }

    private static int CommonSuffix(string a, string b)
    {
        var n = 0;
        while (n < a.Length && n < b.Length && a[a.Length - 1 - n] == b[b.Length - 1 - n]) n++;
        return n;
    }

    // The text in a forgiving form, with where each of its characters came from in the original
    private sealed class NormalizedText
    {
        private readonly string _value;
        private readonly List<(int Start, int End)> _origins;

        private NormalizedText(string value, List<(int Start, int End)> origins)
        {
            _value = value;
            _origins = origins;
        }

        public static NormalizedText Of(string text)
        {
            var builder = new StringBuilder(text.Length);
            var origins = new List<(int, int)>(text.Length);
            var lastWasSpace = false;

            var elements = StringInfo.GetTextElementEnumerator(text);
            while (elements.MoveNext())
            {
                var element = elements.GetTextElement();
                var start = elements.ElementIndex;
                var end = start + element.Length;

                if (element.All(char.IsWhiteSpace))
                {
                    if (lastWasSpace)
                    {
                        // The run of spaces grows to cover this one too
                        origins[^1] = (origins[^1].Item1, end);
                        continue;
                    }

                    builder.Append(' ');
                    origins.Add((start, end));
                    lastWasSpace = true;
                    continue;
                }

                lastWasSpace = false;
                foreach (var c in Element(element))
                {
                    builder.Append(c);
                    origins.Add((start, end));
                }
            }

            return new NormalizedText(builder.ToString(), origins);
        }

        // The same rules for a short string that needs no map back
        public static string Simple(string text) => Of(text)._value;

        public List<TextAnchor> FindAll(string fragment)
        {
            var needle = Simple(fragment).Trim();
            var found = new List<TextAnchor>();
            if (needle.Length == 0) return found;

            var at = _value.IndexOf(needle, StringComparison.Ordinal);
            while (at >= 0)
            {
                found.Add(new TextAnchor(_origins[at].Start, _origins[at + needle.Length - 1].End));
                at = _value.IndexOf(needle, at + 1, StringComparison.Ordinal);
            }

            return found;
        }

        private static string Element(string element)
        {
            var composed = element.Normalize(NormalizationForm.FormC).ToLowerInvariant();
            var builder = new StringBuilder(composed.Length);
            foreach (var c in composed)
            {
                builder.Append(c switch
                {
                    '‘' or '’' or '‚' or '′' or '`' or '´' => '\'',
                    '“' or '”' or '„' or '«' or '»' or '″' => '"',
                    '–' or '—' or '−' => '-',
                    ' ' => ' ',
                    _ => c,
                });
            }

            return builder.ToString();
        }
    }
}
