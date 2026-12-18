using Application.LevelTest;
using Shouldly;
using Xunit;

namespace UnitTests.LevelTest;

public class LevelScaleTests
{
    [Theory]
    [InlineData("A1", -2.5)]
    [InlineData("B1", -0.5)]
    [InlineData("C2", 2.5)]
    public void Difficulty_IsOneStepPerLevel(string level, double difficulty) =>
        LevelScale.Difficulty(level).ShouldBe(difficulty);

    [Theory]
    [InlineData(0.5, "B1", null)]
    [InlineData(0.1, "B1", "A2")]
    [InlineData(0.8, "B1", "B2")]
    [InlineData(-1.5, "A1", null)]
    [InlineData(-1.1, "A1", "A2")]
    // Below A1 and above C2 there is nothing to lean to
    [InlineData(-4.0, "A1", null)]
    [InlineData(3.1, "C2", "C1")]
    [InlineData(5.0, "C2", null)]
    public void FromAbility_GivesTheLevel_AndTheNeighbourInTheOuterThirds(double ability, string level, string? closer)
    {
        var result = LevelScale.FromAbility(ability);

        result.Level.ShouldBe(level);
        result.CloserTo.ShouldBe(closer);
    }

    [Theory]
    [InlineData(0.5, 0.5)]
    [InlineData(0.9, 0.1)]
    [InlineData(-4.0, 3.0)]
    public void DistanceToEdge_IsToTheNearestEdgeBetweenTwoLevels(double ability, double distance) =>
        LevelScale.DistanceToEdge(ability).ShouldBe(distance, 1e-9);
}

public class LevelTestEngineTests
{
    private static readonly LevelTestBanks Banks = new();

    private static LevelTestAnswer Answer(string level, bool correct, LevelTestSkill skill = LevelTestSkill.Grammar,
        string topic = "t", string? id = null) =>
        new(id ?? Guid.NewGuid().ToString("N")[..8], level, skill, topic, 4, correct);

    // A learner of the given true ability answering until the engine stops
    private static (LevelTestOutcome Outcome, List<LevelTestItem> Asked) Simulate(LevelTestBank bank, double ability, int seed)
    {
        var random = new Random(seed);
        var answers = new List<LevelTestAnswer>();
        var asked = new List<LevelTestItem>();
        while (LevelTestEngine.Next(bank, answers, seed) is { } item)
        {
            var correct = random.NextDouble() < LevelTestEngine.Chance(ability, LevelScale.Difficulty(item.Level), item.Options.Count);
            answers.Add(new LevelTestAnswer(item.Id, item.Level, item.Skill, item.Topic, item.Options.Count, correct));
            asked.Add(item);
        }
        return (LevelTestEngine.Result(answers), asked);
    }

    [Fact]
    public void Chance_IsHalfwayAboveGuessing_WhenAbilityMeetsDifficulty() =>
        LevelTestEngine.Chance(0.5, 0.5, 4).ShouldBe(0.625, 1e-9);

    [Fact]
    public void Estimate_WithoutAnswers_IsThePrior()
    {
        var (ability, error) = LevelTestEngine.Estimate([]);

        ability.ShouldBe(0, 0.01);
        error.ShouldBeInRange(1.7, 2.0);
    }

    [Fact]
    public void Estimate_MovesUpWithRightAnswers_AndDownWithWrongOnes()
    {
        var up = LevelTestEngine.Estimate([Answer("B1", true), Answer("B2", true), Answer("C1", true)]).Ability;
        var down = LevelTestEngine.Estimate([Answer("B1", false), Answer("A2", false), Answer("A1", false)]).Ability;

        up.ShouldBeGreaterThan(0.5);
        down.ShouldBeLessThan(-0.5);
    }

    [Theory]
    [InlineData("en-GB")]
    [InlineData("nb")]
    public void FirstQuestion_IsB1(string language)
    {
        var bank = Banks.Get(language)!;

        for (var seed = 0; seed < 20; seed++)
            LevelTestEngine.Next(bank, [], seed)!.Level.ShouldBe("B1");
    }

    [Fact]
    public void Next_IsTheSame_ForTheSameSeedAndAnswers()
    {
        var bank = Banks.Get("en-GB")!;
        var first = LevelTestEngine.Next(bank, [], 7)!;
        var answers = new[] { new LevelTestAnswer(first.Id, first.Level, first.Skill, first.Topic, first.Options.Count, true) };

        LevelTestEngine.Next(bank, answers, 7)!.Id.ShouldBe(LevelTestEngine.Next(bank, answers, 7)!.Id);
        Enumerable.Range(0, 20).Select(seed => LevelTestEngine.Next(bank, [], seed)!.Id).Distinct().Count().ShouldBeGreaterThan(1);
    }

    [Fact]
    public void IsDone_NotBeforeTheMinimum_AlwaysAtTheMaximum()
    {
        var few = Enumerable.Range(0, LevelTestEngine.MinItems - 1).Select(_ => Answer("C2", true)).ToList();
        var many = Enumerable.Range(0, LevelTestEngine.MaxItems).Select(i => Answer("B1", i % 2 == 0)).ToList();

        LevelTestEngine.IsDone(few).ShouldBeFalse();
        LevelTestEngine.IsDone(many).ShouldBeTrue();
    }

    [Theory]
    [InlineData("en-GB")]
    [InlineData("nb")]
    public void SimulatedLearners_LandAtTheirLevel(string language)
    {
        var bank = Banks.Get(language)!;
        const int runs = 120;
        var report = new List<string>();
        var farOff = 0;
        var exactTotal = 0;

        for (var index = 0; index < LevelScale.Levels.Length; index++)
        {
            // The middle of the level's band
            var ability = LevelScale.BandStart(index) + 0.5;
            var exact = 0;
            for (var run = 0; run < runs; run++)
            {
                var (outcome, asked) = Simulate(bank, ability, 1000 * index + run);
                asked.Count.ShouldBeInRange(LevelTestEngine.MinItems, LevelTestEngine.MaxItems);
                var distance = Math.Abs(LevelScale.Index(outcome.Level) - index);
                if (distance == 0) exact++;
                if (distance > 1) farOff++;
            }
            exactTotal += exact;
            report.Add($"{LevelScale.Levels[index]}: {exact}/{runs}");
        }

        var summary = string.Join(", ", report);
        farOff.ShouldBe(0, summary);
        // At the middle of a band about three in four land exactly; the rest one level off
        exactTotal.ShouldBeGreaterThan(runs * LevelScale.Levels.Length * 2 / 3, summary);
    }

    [Fact]
    public void AQuestion_IsNeverAskedTwice_AndATextIsReadOnce()
    {
        var bank = Banks.Get("nb")!;
        for (var seed = 0; seed < 40; seed++)
        {
            var (_, asked) = Simulate(bank, seed % 6 - 2.5, seed);

            asked.Select(x => x.Id).Distinct().Count().ShouldBe(asked.Count);
            var texts = asked.Where(x => x.Text is not null).Select(x => x.Text).ToList();
            texts.Distinct().Count().ShouldBe(texts.Count);
        }
    }

    [Fact]
    public void TheMix_HasEverySkill()
    {
        var (outcome, asked) = Simulate(Banks.Get("en-GB")!, 0.5, 3);

        asked.Count(x => x.Skill == LevelTestSkill.Grammar).ShouldBeGreaterThan(asked.Count(x => x.Skill == LevelTestSkill.Reading));
        outcome.Skills.Select(x => x.Skill).ShouldBe([LevelTestSkill.Grammar, LevelTestSkill.Vocabulary, LevelTestSkill.Reading]);
    }

    [Fact]
    public void OptionOrder_IsAPermutation_StableForASeed_AndMovesTheRightAnswer()
    {
        var bank = Banks.Get("en-GB")!;
        var item = bank.Items[0];

        var order = LevelTestEngine.OptionOrder(item, 42);

        order.Order().ShouldBe(Enumerable.Range(0, item.Options.Count));
        LevelTestEngine.OptionOrder(item, 42).ShouldBe(order);
        // In the bank the right option always comes first; once shown it must not
        var firstShown = bank.Items.Count(x => LevelTestEngine.OptionOrder(x, 42)[0] == x.Answer);
        firstShown.ShouldBeLessThan(bank.Items.Count / 2);
    }

    [Fact]
    public void Result_SeparatesSkills_AndTopics()
    {
        // Grammar right up to C2, vocabulary wrong from A1. A mistake at A1 is below any level, a right C2 answer
        // above any level but C2, so the topics don't depend on where exactly the estimate lands
        var answers = new List<LevelTestAnswer>();
        foreach (var level in new[] { "A2", "B1", "B2", "C1", "C2", "C2" })
            answers.Add(Answer(level, true, LevelTestSkill.Grammar, "tenses"));
        foreach (var level in new[] { "A1", "A2", "B1" })
            answers.Add(Answer(level, false, LevelTestSkill.Vocabulary, "food"));
        answers.Add(Answer("A1", true, LevelTestSkill.Vocabulary, "home"));
        answers.Add(Answer("B1", true, LevelTestSkill.Reading, "travel"));
        answers.Add(Answer("C2", false, LevelTestSkill.Reading, "work"));

        var result = LevelTestEngine.Result(answers);

        result.Level.ShouldNotBe("C2");
        result.Answered.ShouldBe(answers.Count);
        result.Correct.ShouldBe(answers.Count(x => x.Correct));
        result.Skills.Single(x => x.Skill == LevelTestSkill.Grammar).Relation.ShouldBe(LevelTestSkillRelation.Strength);
        result.Skills.Single(x => x.Skill == LevelTestSkill.Vocabulary).Relation.ShouldBe(LevelTestSkillRelation.Weakness);
        result.WeakTopics.ShouldBe(["food"]);
        result.StrongTopics.ShouldContain("tenses");
        // A mistake above the level is not a weakness
        result.WeakTopics.ShouldNotContain("work");
    }

    [Fact]
    public void Result_Topics_FollowTheLevel()
    {
        var bank = Banks.Get("en-GB")!;
        for (var seed = 0; seed < 30; seed++)
        {
            var random = new Random(seed);
            var answers = new List<LevelTestAnswer>();
            while (LevelTestEngine.Next(bank, answers, seed) is { } item)
                answers.Add(new LevelTestAnswer(item.Id, item.Level, item.Skill, item.Topic, item.Options.Count,
                    random.NextDouble() < LevelTestEngine.Chance(seed % 6 - 2.5, LevelScale.Difficulty(item.Level), item.Options.Count)));

            var result = LevelTestEngine.Result(answers);
            var index = LevelScale.Index(result.Level);

            result.WeakTopics.Count.ShouldBeLessThanOrEqualTo(LevelTestEngine.TopicsShown);
            result.WeakTopics.ShouldAllBe(t => answers.Any(a => a.Topic == t && !a.Correct && LevelScale.Index(a.Level) <= index));
            result.StrongTopics.ShouldAllBe(t => answers.Any(a => a.Topic == t && a.Correct && LevelScale.Index(a.Level) > index));
            result.StrongTopics.ShouldAllBe(t => !result.WeakTopics.Contains(t));
        }
    }
}

public class LevelTestBanksTests
{
    private static readonly LevelTestBanks Banks = new();

    private static LevelTestBank Bank(string language = "en-GB", Func<int, LevelTestItem>? item = null)
    {
        var items = LevelScale.Levels
            .SelectMany(level => Enumerable.Range(0, LevelTestEngine.MaxItems / 2)
                .Select(i => new LevelTestItem($"{level}-{i}", level, LevelTestSkill.Grammar, "t", null, "stem", ["a", "b", "c"], 0)))
            .ToList();
        if (item is not null) items[0] = item(0);
        return new LevelTestBank
        {
            Language = language,
            Version = "v",
            Topics = [new LevelTestTopic("t", new Dictionary<string, string> { ["uk"] = "т" })],
            Items = items,
            Writing = [],
        };
    }

    [Fact]
    public void TheShippedBanks_Load_WithEveryLevelAndAWritingTask()
    {
        Banks.Languages.ShouldBe(["en-GB", "nb"]);
        foreach (var language in Banks.Languages)
        {
            var bank = Banks.Get(language)!;
            bank.Items.Count.ShouldBeInRange(150, 250);
            foreach (var level in LevelScale.Levels)
            {
                bank.Items.Count(x => x.Level == level).ShouldBeGreaterThanOrEqualTo(30, $"{language} {level}");
                bank.Writing.ShouldContain(x => x.Level == level, $"{language} {level}");
            }
            bank.Items.ShouldAllBe(x => bank.Topic(x.Topic) != null);
            bank.Topics.ShouldAllBe(x => x.Names.ContainsKey("uk") && x.Names.ContainsKey("en-GB") && x.Names.ContainsKey("nb"));
            bank.Find(bank.Items[5].Id).ShouldBe(bank.Items[5]);
        }
    }

    [Fact]
    public void AnUnknownLanguage_HasNoBank() => Banks.Get("xx").ShouldBeNull();

    [Fact]
    public void AValidBank_IsAccepted() => Should.NotThrow(() => LevelTestBanks.From([Bank()]));

    [Fact]
    public void ABankForALanguageTheAppDoesNotKnow_IsRejected() =>
        Should.Throw<InvalidOperationException>(() => LevelTestBanks.From([Bank("xx")]));

    [Fact]
    public void RepeatedIds_AreRejected() =>
        Should.Throw<InvalidOperationException>(() => LevelTestBanks.From([Bank(item: _ =>
            new LevelTestItem("A1-1", "A1", LevelTestSkill.Grammar, "t", null, "stem", ["a", "b", "c"], 0))]));

    [Fact]
    public void AnAnswerOutsideTheOptions_IsRejected() =>
        Should.Throw<InvalidOperationException>(() => LevelTestBanks.From([Bank(item: _ =>
            new LevelTestItem("x", "A1", LevelTestSkill.Grammar, "t", null, "stem", ["a", "b", "c"], 3))]));

    [Fact]
    public void AnUnknownTopic_IsRejected() =>
        Should.Throw<InvalidOperationException>(() => LevelTestBanks.From([Bank(item: _ =>
            new LevelTestItem("x", "A1", LevelTestSkill.Grammar, "nope", null, "stem", ["a", "b", "c"], 0))]));

    [Fact]
    public void TooFewItemsAtALevel_AreRejected()
    {
        var bank = Bank();
        var thin = new LevelTestBank
        {
            Language = bank.Language, Version = bank.Version, Topics = bank.Topics, Writing = bank.Writing,
            Items = bank.Items.Where(x => x.Level != "C2" || x.Id == "C2-0").ToList(),
        };

        Should.Throw<InvalidOperationException>(() => LevelTestBanks.From([thin]));
    }
}
