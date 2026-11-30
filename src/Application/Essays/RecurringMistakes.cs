using Domain.Utility.Essay;

namespace Application.Essays;

// One correction of the latest completed review of an essay, as recurring mistakes read it
public sealed record ReviewedCorrectionRow(
    Guid EssayId,
    string Language,
    DateTime ReviewedAt,
    Guid CorrectionId,
    string RuleCode,
    EssayCorrectionCategory Category,
    string Original,
    string Suggestion,
    string Explanation);

public sealed record RecurringMistake(
    string Language,
    string RuleCode,
    EssayCorrectionCategory Category,
    int Essays,
    DateTime LastSeenAt,
    IReadOnlyList<ReviewedCorrectionRow> Examples);

// A rule counts once per essay, in the last essays of a language: "third time" means three of them broke it.
// "other" never counts, it is no rule. Pure, so it is tested without a database
public static class RecurringMistakes
{
    public const int ExamplesShown = 3;

    public static IReadOnlyList<RecurringMistake> Find(
        IEnumerable<ReviewedCorrectionRow> rows,
        int windowEssays,
        int threshold)
    {
        var result = new List<RecurringMistake>();

        foreach (var language in rows.GroupBy(x => x.Language))
        {
            var recentEssays = language
                .GroupBy(x => x.EssayId)
                .OrderByDescending(g => g.Max(x => x.ReviewedAt))
                .Take(windowEssays)
                .Select(g => g.Key)
                .ToHashSet();

            var recent = language.Where(x => recentEssays.Contains(x.EssayId) && x.RuleCode != RuleTaxonomy.Other);

            foreach (var rule in recent.GroupBy(x => x.RuleCode))
            {
                var essays = rule.Select(x => x.EssayId).Distinct().Count();
                if (essays < threshold) continue;

                var newest = rule.OrderByDescending(x => x.ReviewedAt).ToList();
                result.Add(new RecurringMistake(
                    language.Key,
                    rule.Key,
                    newest.GroupBy(x => x.Category).OrderByDescending(g => g.Count()).First().Key,
                    essays,
                    newest[0].ReviewedAt,
                    newest.Take(ExamplesShown).ToList()));
            }
        }

        return result.OrderByDescending(x => x.Essays).ThenByDescending(x => x.LastSeenAt).ToList();
    }
}
