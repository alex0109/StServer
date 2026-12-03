using Domain.Utility.Activity;

namespace Application.MaterialHistory;

// One event of the activity log, as session detection and the daily stats read it
public sealed record ActivityPoint(
    Guid MaterialId,
    MaterialActivityType Type,
    DateTime At,
    DateTime? ContainerStartedAt,
    bool? Correct,
    // The question, word or note it was about; none for status changes
    Guid? ItemId = null,
    // "I was right": a learner's own correction, no points for it
    bool Overridden = false);

public sealed record StudySession(Guid MaterialId, DateTime Start, DateTime End, int Events);

// The only definition of a sitting and of time spent studying. Times are server timestamps, never what a
// client reported; durations are taken in UTC, so a clock change doesn't stretch or shrink them
public static class StudySessions
{
    // A longer pause between two events of a material starts a new sitting on it
    public static readonly TimeSpan SessionGap = TimeSpan.FromMinutes(30);

    // At most this much of a pause counts as study, so a tab left open doesn't
    public static readonly TimeSpan IdleCap = TimeSpan.FromMinutes(5);

    // Time each event earned, in the order of the stream: the whole user's events, every material, by time.
    // An event earns the pause since the event before it, whatever material that was, so materials taking
    // turns in "Today" never count the same minutes twice. After a break the first event earns the time
    // since its attempt or session started; an event outside of one (a word typed in) earns nothing then
    public static TimeSpan[] Earned(IReadOnlyList<ActivityPoint> stream)
    {
        var earned = new TimeSpan[stream.Count];

        for (var i = 0; i < stream.Count; i++)
        {
            var point = stream[i];
            DateTime? since = null;

            if (i > 0 && point.At - stream[i - 1].At <= SessionGap)
                since = stream[i - 1].At;
            else if (point.ContainerStartedAt is { } started && started <= point.At && point.At - started <= SessionGap)
                since = started;

            earned[i] = since is { } from ? Min(point.At - from, IdleCap) : TimeSpan.Zero;
        }

        return earned;
    }

    // Sittings on each material: its own events with no pause over SessionGap between them
    public static List<StudySession> Sessions(IEnumerable<ActivityPoint> stream) =>
        stream
            .GroupBy(x => x.MaterialId)
            .SelectMany(g => OfOneMaterial(g.Key, g.OrderBy(x => x.At).ToList()))
            .OrderBy(x => x.Start)
            .ToList();

    private static IEnumerable<StudySession> OfOneMaterial(Guid materialId, List<ActivityPoint> points)
    {
        if (points.Count == 0) yield break;

        var start = points[0].At;
        var end = start;
        var count = 1;

        foreach (var point in points.Skip(1))
        {
            if (point.At - end > SessionGap)
            {
                yield return new StudySession(materialId, start, end, count);
                start = point.At;
                count = 0;
            }

            end = point.At;
            count++;
        }

        yield return new StudySession(materialId, start, end, count);
    }

    private static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
}
