using Application.Essays;
using Domain.Utility.Essay;
using Shouldly;

namespace UnitTests.Essays;

public class CorrectionAnchoringTests
{
    private static TextAnchor? One(string text, string original, string? before = null, string? after = null) =>
        CorrectionAnchoring.Locate(text, [new AnchorRequest(original, before, after)])[0];

    [Fact]
    public void ExactFragment_IsFoundWithJavaScriptOffsets()
    {
        var text = "Ich gehe morgen in die Schule, weil ich muss lernen.";

        var anchor = One(text, "ich muss lernen");

        anchor.ShouldNotBeNull();
        text[anchor.Value.Start..anchor.Value.End].ShouldBe("ich muss lernen");
    }

    [Fact]
    public void RepeatedFragment_IsChosenByItsContext()
    {
        var text = "I has a dog. My sister has a cat. I has a bird too.";

        var anchor = One(text, "I has", before: "cat. ", after: " a bird");

        anchor.ShouldBe(new TextAnchor(34, 39));
    }

    [Fact]
    public void RepeatedFragment_WithoutContext_FollowsTheReadingOrder()
    {
        var text = "the the end, the start";

        var anchors = CorrectionAnchoring.Locate(text, [new AnchorRequest("the"), new AnchorRequest("the"), new AnchorRequest("the")]);

        anchors.Select(x => x!.Value.Start).ShouldBe([0, 4, 13]);
    }

    [Fact]
    public void DecomposedLetters_AndTypographicQuotes_StillMatch()
    {
        // "Grüße" written with a combining diaeresis, and a curly apostrophe in the text
        var text = "Viele Grüße, it’s fine";

        var greeting = One(text, "Grüße");
        var contraction = One(text, "it's");

        greeting.ShouldNotBeNull();
        text[greeting.Value.Start..greeting.Value.End].ShouldBe("Grüße");
        contraction.ShouldNotBeNull();
        text[contraction.Value.Start..contraction.Value.End].ShouldBe("it’s");
    }

    [Fact]
    public void ExtraSpacesAndCase_StillMatch()
    {
        var text = "Jeg  bor i\nOslo nå.";

        var anchor = One(text, "jeg bor i oslo");

        anchor.ShouldNotBeNull();
        text[anchor.Value.Start..anchor.Value.End].ShouldBe("Jeg  bor i\nOslo");
    }

    [Fact]
    public void FragmentNotInTheText_IsNotAnchored()
    {
        One("A short text.", "a long text").ShouldBeNull();
        One("A short text.", "").ShouldBeNull();
    }

    [Fact]
    public void Overlaps_KeepTheEarlierThenLongerThenMoreSevere()
    {
        var corrections = new List<(TextAnchor?, EssayCorrectionSeverity)>
        {
            (new TextAnchor(5, 10), EssayCorrectionSeverity.Minor),
            (new TextAnchor(0, 7), EssayCorrectionSeverity.Minor),
            (new TextAnchor(12, 15), EssayCorrectionSeverity.Minor),
            (new TextAnchor(12, 15), EssayCorrectionSeverity.Major),
            (null, EssayCorrectionSeverity.Major),
            (new TextAnchor(20, 22), EssayCorrectionSeverity.Minor),
            (new TextAnchor(20, 25), EssayCorrectionSeverity.Minor),
        };

        var kept = CorrectionAnchoring.KeepNonOverlapping(corrections);

        kept.OrderBy(x => x).ShouldBe([1, 3, 6]);
    }

    [Fact]
    public void Overlaps_AreResolvedTheSameWayEveryTime()
    {
        var corrections = Enumerable.Range(0, 20)
            .Select(i => ((TextAnchor?)new TextAnchor(i % 7, i % 7 + 3), (EssayCorrectionSeverity)(i % 2)))
            .ToList();

        var first = CorrectionAnchoring.KeepNonOverlapping(corrections).OrderBy(x => x).ToList();
        var second = CorrectionAnchoring.KeepNonOverlapping(corrections).OrderBy(x => x).ToList();

        second.ShouldBe(first);
    }
}
