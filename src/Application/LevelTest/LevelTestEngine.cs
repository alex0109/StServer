namespace Application.LevelTest;

// One answered question, with what the result needs from the bank kept alongside, so a later bank can't change it
public sealed record LevelTestAnswer(string ItemId, string Level, LevelTestSkill Skill, string Topic, int Options, bool Correct);

public enum LevelTestSkillRelation
{
    Even,
    Strength,
    Weakness,
}

public sealed record LevelTestSkillResult(
    LevelTestSkill Skill, int Answered, int Correct, string Level, LevelTestSkillRelation Relation);

public sealed record LevelTestOutcome(
    string Level,
    string? CloserTo,
    double Ability,
    double StandardError,
    int Answered,
    int Correct,
    IReadOnlyList<LevelTestSkillResult> Skills,
    // Topic keys with mistakes at or below the level, the most first; and topics answered right above it
    IReadOnlyList<string> WeakTopics,
    IReadOnlyList<string> StrongTopics);

// The adaptive test, without storage: a Rasch-type model with guessing. Each answer updates the estimate of the
// learner's ability (the mean of its posterior on a grid); the next question is taken from the level that tells the
// most about that estimate. Everything is deterministic for a seed, so tests and a reloaded page see the same
public static class LevelTestEngine
{
    public const int MinItems = 25;
    public const int MaxItems = 35;

    // How sharply the chance of a right answer rises with ability; one value for every question, as nothing is
    // calibrated on real answers yet
    public const double Discrimination = 1.4;

    // Before any answer the estimate sits where B1 begins, so the first question is a B1 one
    public const double PriorMean = 0.0;
    public const double PriorSd = 2.0;

    // Stop early only when the estimate is precise and not on the edge between two levels
    public const double StopError = 0.42;
    public const double EdgeMargin = 0.2;

    // A skill is a strength or a weakness when its own estimate is this far from the overall one
    public const double SkillGap = 0.5;
    public const int TopicsShown = 4;

    private static readonly (LevelTestSkill Skill, double Share)[] Mix =
    [
        (LevelTestSkill.Grammar, 0.45),
        (LevelTestSkill.Vocabulary, 0.35),
        (LevelTestSkill.Reading, 0.20),
    ];

    private static readonly double[] Grid = Enumerable.Range(0, 201).Select(i => -5.0 + i * 0.05).ToArray();

    public static double Chance(double ability, double difficulty, int options)
    {
        var guess = 1.0 / Math.Max(options, 2);
        return guess + (1 - guess) / (1 + Math.Exp(-Discrimination * (ability - difficulty)));
    }

    // Fisher information of a question at this ability
    public static double Information(double ability, double difficulty, int options)
    {
        var guess = 1.0 / Math.Max(options, 2);
        var p = Chance(ability, difficulty, options);
        var rise = (p - guess) / (1 - guess);
        return Discrimination * Discrimination * (1 - p) / p * rise * rise;
    }

    // The posterior mean and standard deviation of the ability
    public static (double Ability, double Error) Estimate(IEnumerable<LevelTestAnswer> answers, double mean = PriorMean, double sd = PriorSd)
    {
        var list = answers as IReadOnlyCollection<LevelTestAnswer> ?? answers.ToList();
        var logs = new double[Grid.Length];
        for (var i = 0; i < Grid.Length; i++)
        {
            var theta = Grid[i];
            var log = -0.5 * Math.Pow((theta - mean) / sd, 2);
            foreach (var answer in list)
            {
                var p = Chance(theta, LevelScale.Difficulty(answer.Level), answer.Options);
                log += Math.Log(answer.Correct ? p : 1 - p);
            }
            logs[i] = log;
        }

        // Shifted by the largest value, so long tests don't underflow
        var top = logs.Max();
        double total = 0, sum = 0, squares = 0;
        for (var i = 0; i < Grid.Length; i++)
        {
            var weight = Math.Exp(logs[i] - top);
            total += weight;
            sum += weight * Grid[i];
            squares += weight * Grid[i] * Grid[i];
        }
        var ability = sum / total;
        var variance = Math.Max(squares / total - ability * ability, 0);
        return (ability, Math.Sqrt(variance));
    }

    public static bool IsDone(IReadOnlyList<LevelTestAnswer> answers)
    {
        if (answers.Count >= MaxItems) return true;
        if (answers.Count < MinItems) return false;
        var (ability, error) = Estimate(answers);
        return error <= StopError && LevelScale.DistanceToEdge(ability) >= EdgeMargin;
    }

    // The next question, or null when the test is over or the bank has nothing left to ask
    public static LevelTestItem? Next(LevelTestBank bank, IReadOnlyList<LevelTestAnswer> answers, int seed)
    {
        if (IsDone(answers)) return null;

        var used = answers.Select(x => x.ItemId).ToHashSet(StringComparer.Ordinal);
        // A text is read once: its second question would mostly test the memory of the first
        var readTexts = bank.Items.Where(x => x.Text is not null && used.Contains(x.Id)).Select(x => x.Text!).ToHashSet();
        var (ability, _) = Estimate(answers);
        var counts = Mix.ToDictionary(x => x.Skill, x => answers.Count(a => a.Skill == x.Skill));

        var levels = LevelScale.Levels
            .Select((level, index) => (Level: level, Index: index, Info: Information(ability, LevelScale.Difficulty(level), 4)))
            .OrderByDescending(x => x.Info)
            .ThenBy(x => x.Index);

        foreach (var (level, _, _) in levels)
        {
            var candidates = bank.Items
                .Where(x => x.Level == level && !used.Contains(x.Id) && (x.Text is null || !readTexts.Contains(x.Text)))
                .ToList();
            if (candidates.Count == 0) continue;

            // The skill furthest behind its share of the test so far
            var skill = Mix
                .Where(x => candidates.Any(c => c.Skill == x.Skill))
                .OrderByDescending(x => x.Share * (answers.Count + 1) - counts[x.Skill])
                .First().Skill;
            var pool = candidates.Where(x => x.Skill == skill).ToList();
            var random = new Random(unchecked(seed * 31 + answers.Count));
            return pool[random.Next(pool.Count)];
        }
        return null;
    }

    // Where each option of a question is shown in one attempt: order[position] is the option's index in the bank
    public static int[] OptionOrder(LevelTestItem item, int seed)
    {
        var order = Enumerable.Range(0, item.Options.Count).ToArray();
        new Random(unchecked(seed ^ StableHash(item.Id))).Shuffle(order);
        return order;
    }

    public static LevelTestOutcome Result(IReadOnlyList<LevelTestAnswer> answers)
    {
        var (ability, error) = Estimate(answers);
        var (level, closer) = LevelScale.FromAbility(ability);
        var index = LevelScale.Index(level);

        var skills = Mix
            .Select(x => x.Skill)
            .Select(skill => (Skill: skill, Answers: answers.Where(a => a.Skill == skill).ToList()))
            .Where(x => x.Answers.Count > 0)
            .Select(x =>
            {
                // Its own estimate, pulled towards the overall one: a few questions alone say little
                var (own, _) = Estimate(x.Answers, ability, 1.0);
                var relation = (own - ability) switch
                {
                    >= SkillGap => LevelTestSkillRelation.Strength,
                    <= -SkillGap => LevelTestSkillRelation.Weakness,
                    _ => LevelTestSkillRelation.Even,
                };
                return new LevelTestSkillResult(x.Skill, x.Answers.Count, x.Answers.Count(a => a.Correct),
                    LevelScale.FromAbility(own).Level, relation);
            })
            .ToList();

        var weak = answers
            .Where(a => !a.Correct && LevelScale.Index(a.Level) <= index)
            .GroupBy(a => a.Topic)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => g.Key)
            .Take(TopicsShown)
            .ToList();
        var strong = answers
            .Where(a => a.Correct && LevelScale.Index(a.Level) > index && !weak.Contains(a.Topic))
            .GroupBy(a => a.Topic)
            .OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => g.Key)
            .Take(TopicsShown)
            .ToList();

        return new LevelTestOutcome(level, closer, Math.Round(ability, 3), Math.Round(error, 3), answers.Count,
            answers.Count(a => a.Correct), skills, weak, strong);
    }

    // FNV-1a: string.GetHashCode differs between processes
    private static int StableHash(string value)
    {
        unchecked
        {
            var hash = (int)2166136261;
            foreach (var c in value) hash = (hash ^ c) * 16777619;
            return hash;
        }
    }
}
