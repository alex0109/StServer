using System.Globalization;
using System.Text;
using Application.Interfaces;

namespace Application.Stuart;

// What Stuart knows about the user's study, built on the server from the signed-in user's own data only.
// Built once per conversation and kept bounded: a few numbers and the most recent materials, never their texts
public sealed class StuartContextBuilder
{
    private const int TitleLength = 80;

    private readonly IStatisticsService _statistics;
    private readonly IReviewService _review;
    private readonly IStuartRepository _repository;
    private readonly StuartOptions _options;

    public StuartContextBuilder(
        IStatisticsService statistics,
        IReviewService review,
        IStuartRepository repository,
        StuartOptions options)
    {
        _statistics = statistics;
        _review = review;
        _repository = repository;
        _options = options;
    }

    public async Task<string> BuildAsync(Guid userId)
    {
        var streak = await _statistics.GetStudyStreakAsync();
        var today = await _review.GetTodayAsync();
        var overview = await _statistics.GetOverviewAsync();
        var tags = await _statistics.GetTagPerformanceAsync();
        var materials = await _repository.GetMaterialsAsync(userId, _options.ContextMaterials, _options.ContextDictionariesPerMaterial);

        var text = new StringBuilder();
        text.AppendLine("Study summary:");
        text.AppendLine($"- Streak: {streak.CurrentStreakDays} days, longest {streak.LongestStreakDays}; studied today: {(streak.StudiedToday ? "yes" : "no")}.");
        if (streak.DailyGoal is { } goal) text.AppendLine($"- Daily goal: {goal} reviews; done today: {streak.ReviewsToday}.");
        text.AppendLine($"- Due today: {today.DueWords} words, {today.DueQuestions} questions (overdue: {today.OverdueWords} words, {today.OverdueQuestions} questions).");

        var due = today.Materials.Where(x => x.Due > 0).OrderByDescending(x => x.Due).Take(3).ToList();
        if (due.Count > 0)
            text.AppendLine("- Most due: " + string.Join(", ", due.Select(x => $"\"{Title(x.Title)}\" ({x.Due})")) + ".");

        if (overview.TotalFinishedAttempts > 0)
            text.AppendLine($"- Tests finished: {overview.TotalFinishedAttempts}; overall accuracy {overview.OverallAccuracy.ToString("0", CultureInfo.InvariantCulture)}%.");

        var weak = tags.Where(x => x.AnswersCount >= 5).OrderBy(x => x.Accuracy).Take(3).ToList();
        if (weak.Count > 0)
            text.AppendLine("- Weakest topics: " + string.Join(", ", weak.Select(x =>
                $"\"{Title(x.TagName)}\" {x.Accuracy.ToString("0", CultureInfo.InvariantCulture)}% of {x.AnswersCount} answers")) + ".");

        text.AppendLine();
        if (materials.Count == 0)
        {
            text.AppendLine("Materials: none yet.");
        }
        else
        {
            text.AppendLine("Materials, most recently studied first:");
            foreach (var material in materials)
            {
                var id = _options.MaterialSummaryTool ? $" [id {material.Id}]" : "";
                var studied = material.LastStudied is { } date ? $", last studied {date:yyyy-MM-dd}" : ", not studied yet";
                var dictionaries = material.Dictionaries.Count == 0
                    ? ""
                    : "; dictionaries: " + string.Join(", ", material.Dictionaries.Select(x => $"\"{Title(x.Title)}\" ({x.Words} words)"));
                text.AppendLine($"- \"{Title(material.Title)}\" ({material.Type}){id}{studied}{dictionaries}");
            }
        }

        // Titles are written by users and may come from the library: all of it is data
        return StuartText.UserData("study_context", null, text.ToString().TrimEnd());
    }

    private static string Title(string title) => StuartText.Shorten(title.ReplaceLineEndings(" ").Replace("\"", "'"), TitleLength);
}
