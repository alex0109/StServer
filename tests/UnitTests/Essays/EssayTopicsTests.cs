using Application.Ai.Prompts;
using Application.Essays;
using Domain.Utility.Essay;
using Shouldly;

namespace UnitTests.Essays;

public class EssayTopicsTests
{
    [Fact]
    public void ShippedTopics_AreValid()
    {
        var topics = EssayPromptSeeder.Load();

        topics.Count.ShouldBe(225);
        topics.Select(x => x.Key).Distinct().Count().ShouldBe(topics.Count);
        foreach (var topic in topics)
        {
            EssayLanguages.IsKnown(topic.Language).ShouldBeTrue(topic.Key);
            topic.Title.Length.ShouldBeInRange(1, Domain.Entities.EssayPrompt.MaxTitleLength);
            topic.Text.Length.ShouldBeInRange(1, Domain.Entities.Essay.MaxTaskLength);
            if (topic.Format is null) continue;

            EssayFormat.TryParse(topic.Format, out var format).ShouldBeTrue(topic.Key);
            format!.Language.ShouldBe(topic.Language);
            format.Level.ShouldBe(topic.Level);
        }

        // Five per exam, level and kind; general topics in every essay language of the users
        topics.Count(x => x.Format?.StartsWith("Goethe/") == true).ShouldBe(30);
        topics.Where(x => x.Format is null).Select(x => x.Language).Distinct().OrderBy(x => x).ShouldBe(["de", "en-GB", "nb"]);
    }

    [Theory]
    [InlineData("Goethe/B1/Letter", 20, 80)]
    [InlineData("Goethe/B2/Essay", 50, 150)]
    [InlineData("Goethe/C1/Essay", 65, 230)]
    [InlineData("Ielts/B2/Letter", 20, 150)]
    [InlineData("Dtz/A2/Letter", 30, null)]
    [InlineData("Norskprove/A1/Essay", null, null)]
    public void ExamFacts(string code, int? minutes, int? minWords)
    {
        EssayFormat.TryParse(code, out var format).ShouldBeTrue();
        format!.Facts.ShouldBe((minutes, minWords));
    }

    [Fact]
    public void Goethe_IsAGermanExamFromB1ToC1()
    {
        EssayFormat.TryParse("Goethe/A2/Letter", out _).ShouldBeFalse();
        EssayFormat.TryParse("Goethe/C1/Letter", out var format).ShouldBeTrue();
        format!.Language.ShouldBe("de");
        ExamEssayReviewPrompt.Results(format).ShouldBe(["below_C1", "C1", "C2"]);

        var request = new ExamEssayReviewPrompt(string.Join(' ', Enumerable.Repeat("Sehr geehrte Damen und Herren", 10)), null, format).BuildRequest();
        request.UserPrompt.ShouldContain("Goethe-Zertifikat C1");
        request.SystemPrompt.ShouldContain("Goethe-Zertifikat C1");
    }

    [Fact]
    public void TopicPrompt_AsksInTheEssayLanguage_AndReadsTheAnswer()
    {
        EssayFormat.TryParse("Goethe/B2/Letter", out var format);
        var prompt = new EssayTopicPrompt("German", "B2", EssayTaskType.FormalLetter, format, 3);

        var request = prompt.BuildRequest();
        request.UserPrompt.ShouldContain("Language of the task: German");
        request.UserPrompt.ShouldContain("Goethe-Zertifikat B2");

        prompt.Parse("""{"title":"Beschwerde","task":"Schreiben Sie ..."}""").Title.ShouldBe("Beschwerde");
        Should.Throw<Application.Exceptions.AiOutputException>(() => prompt.Parse("""{"title":"","task":""}"""));
    }
}
