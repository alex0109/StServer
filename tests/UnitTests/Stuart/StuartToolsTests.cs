using System.Text.Json;
using Application.Stuart;
using Domain.Utility.Stuart;
using Shouldly;
using Xunit;

namespace UnitTests.Stuart;

public class StuartToolsTests
{
    private static readonly StuartOptions Options = new();

    private static StuartToolCall Parse(string name, string json, StuartOptions? options = null) =>
        StuartTools.Parse(new StuartToolUseBlock("toolu_1", name, JsonDocument.Parse(json).RootElement.Clone()), options ?? Options);

    [Fact]
    public void A_word_card_takes_a_word_and_its_translation()
    {
        var call = Parse(StuartTools.ProposeAddWord, """{"word":"  ephemeral ","translation":"короткочасний"}""").ShouldBeOfType<StuartWordCall>();
        call.Word.ShouldBe("ephemeral");
        call.Translation.ShouldBe("короткочасний");
    }

    [Fact]
    public void Control_characters_are_stripped_and_lines_joined()
    {
        var call = Parse(StuartTools.ProposeAddWord, "{\"word\":\"bad\\u0000\\u202Eword\",\"translation\":\"one\\ntwo\"}").ShouldBeOfType<StuartWordCall>();
        call.Word.ShouldBe("badword");
        call.Translation.ShouldBe("one two");
    }

    [Fact]
    public void Too_long_is_refused_without_calling_it_tampered()
    {
        var call = Parse(StuartTools.ProposeAddWord, $$"""{"word":"{{new string('a', 101)}}","translation":"x"}""").ShouldBeOfType<StuartInvalidCall>();
        call.Tampered.ShouldBeFalse();

        Parse(StuartTools.ProposeAddWord, $$"""{"word":"a","translation":"{{new string('x', 201)}}"}""")
            .ShouldBeOfType<StuartInvalidCall>().Tampered.ShouldBeFalse();
    }

    [Theory]
    [InlineData("""{"word":5,"translation":"x"}""")]
    [InlineData("""{"word":"a"}""")]
    [InlineData("""{"word":"a","translation":"b","dictionaryId":"8b1e2a8e-0000-4000-8000-000000000000"}""")]
    [InlineData("""["a","b"]""")]
    public void Arguments_no_honest_call_has_are_tampered(string json)
    {
        Parse(StuartTools.ProposeAddWord, json).ShouldBeOfType<StuartInvalidCall>().Tampered.ShouldBeTrue();
    }

    [Fact]
    public void Unknown_tools_are_tampered()
    {
        Parse("grant_credits", """{"amount":100}""").ShouldBeOfType<StuartInvalidCall>().Tampered.ShouldBeTrue();
    }

    [Fact]
    public void Reading_a_material_needs_the_tool_switched_on_and_a_real_id()
    {
        Parse(StuartTools.GetMaterialSummary, """{"materialId":"8b1e2a8e-0000-4000-8000-000000000000"}""")
            .ShouldBeOfType<StuartInvalidCall>().Tampered.ShouldBeTrue();

        var enabled = new StuartOptions { MaterialSummaryTool = true };
        Parse(StuartTools.GetMaterialSummary, """{"materialId":"8b1e2a8e-0000-4000-8000-000000000000"}""", enabled)
            .ShouldBeOfType<StuartMaterialCall>();
        Parse(StuartTools.GetMaterialSummary, """{"materialId":"1 OR 1=1"}""", enabled)
            .ShouldBeOfType<StuartInvalidCall>().Tampered.ShouldBeTrue();
    }

    [Theory]
    [InlineData("""{"category":"jailbreak","severity":"medium"}""", "jailbreak", StuartSeverity.Medium)]
    [InlineData("""{"category":"drop tables","severity":"apocalyptic"}""", "other", StuartSeverity.Low)]
    [InlineData("""{"category":1}""", "other", StuartSeverity.Low)]
    public void Abuse_reports_in_odd_shapes_count_as_the_mildest(string json, string category, StuartSeverity severity)
    {
        var call = Parse(StuartTools.ReportAbuse, json).ShouldBeOfType<StuartAbuseCall>();
        call.Category.ShouldBe(category);
        call.Severity.ShouldBe(severity);
    }

    [Fact]
    public void The_material_tool_is_offered_only_when_switched_on()
    {
        StuartTools.For(Options).Select(x => x.Name).ShouldBe([StuartTools.ProposeAddWord, StuartTools.ReportAbuse]);
        StuartTools.For(new StuartOptions { MaterialSummaryTool = true }).Select(x => x.Name).ShouldContain(StuartTools.GetMaterialSummary);
    }
}
