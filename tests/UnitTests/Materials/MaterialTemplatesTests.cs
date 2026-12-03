using Application.DTOs.RichTextDocument;
using Application.Materials;
using Domain.Entities;
using Domain.Utility.Material;
using Domain.Utility.Question;
using Shouldly;
using Xunit;

namespace UnitTests.Materials;

public class MaterialTemplatesTests
{
    private static readonly DateTime Now = new(2026, 12, 3, 10, 0, 0, DateTimeKind.Utc);

    private static (Material Material, Assessment Assessment) New(MaterialType type)
    {
        var material = new Material
        {
            Id = Guid.NewGuid(), UserId = Guid.NewGuid(), Title = "M", Type = type, Status = MaterialStatus.inprocess,
            IsActive = true, CreatedAt = Now,
        };
        return (material, new Assessment { Id = Guid.NewGuid(), MaterialId = material.Id, UserId = material.UserId });
    }

    [Fact]
    public void EveryType_HasAnEntry()
    {
        MaterialTypeRegistry.All.Select(x => x.Type).ShouldBe(Enum.GetValues<MaterialType>(), ignoreOrder: true);
        MaterialTypeRegistry.All.Select(x => x.Type).Distinct().Count().ShouldBe(MaterialTypeRegistry.All.Count);
    }

    [Theory]
    [InlineData(MaterialType.article, MaterialTemplate.None, MaterialFirstScreen.Text)]
    [InlineData(MaterialType.video, MaterialTemplate.None, MaterialFirstScreen.VideoLink)]
    [InlineData(MaterialType.practice, MaterialTemplate.None, MaterialFirstScreen.CreateQuestion)]
    [InlineData(MaterialType.test, MaterialTemplate.Test, MaterialFirstScreen.Questions)]
    [InlineData(MaterialType.lecture, MaterialTemplate.LectureNotes, MaterialFirstScreen.Note)]
    [InlineData(MaterialType.book, MaterialTemplate.BookChapter, MaterialFirstScreen.Note)]
    [InlineData(MaterialType.course, MaterialTemplate.CourseDictionary, MaterialFirstScreen.Dictionary)]
    [InlineData(MaterialType.topic, MaterialTemplate.TopicPlan, MaterialFirstScreen.Note)]
    public void EachType_StartsAsAgreed(MaterialType type, MaterialTemplate template, MaterialFirstScreen screen)
    {
        var info = MaterialTypeRegistry.For(type);
        info.Template.ShouldBe(template);
        info.FirstScreen.ShouldBe(screen);
    }

    [Fact]
    public void ATest_GetsHalfAnHourOnEveryLevel_AndNoRows()
    {
        var (material, assessment) = New(MaterialType.test);
        assessment.Difficulties = [QuestionDifficulty.Hard];

        var rows = MaterialTemplates.Apply(material, assessment, MaterialTemplate.Test, "uk", Now);

        assessment.TimerMinutes.ShouldBe(30);
        assessment.Difficulties.ShouldBeEmpty();
        rows.Note.ShouldBeNull();
        rows.Dictionary.ShouldBeNull();
    }

    [Fact]
    public void LectureNotes_HaveThreeSections_InTheInterfaceLanguage()
    {
        var (material, assessment) = New(MaterialType.lecture);

        var note = MaterialTemplates.Apply(material, assessment, MaterialTemplate.LectureNotes, "uk", Now).Note!;

        note.Title.ShouldBe("Конспект");
        note.MaterialId.ShouldBe(material.Id);
        note.UserId.ShouldBe(material.UserId);
        note.SourceKey.ShouldBeNull();
        var headings = RichTextJson.Parse(note.TextContent)!.Content.Where(x => x.Type == "heading").Select(x => x.Content![0].Text);
        headings.ShouldBe(["Головне", "Терміни", "Питання"]);
    }

    [Theory]
    [InlineData("en-GB", "Words")]
    [InlineData("nb", "Ord")]
    [InlineData("uk", "Слова")]
    public void ACourse_GetsADictionary(string language, string title)
    {
        var (material, assessment) = New(MaterialType.course);

        var dictionary = MaterialTemplates.Apply(material, assessment, MaterialTemplate.CourseDictionary, language, Now).Dictionary!;

        dictionary.Title.ShouldBe(title);
        dictionary.MaterialId.ShouldBe(material.Id);
        dictionary.Language.ShouldBeNull();
    }

    [Fact]
    public void ATopic_GetsAnAnswerPlan_AndABook_ItsFirstChapter()
    {
        var (topic, topicTest) = New(MaterialType.topic);
        var plan = MaterialTemplates.Apply(topic, topicTest, MaterialTemplate.TopicPlan, "en-GB", Now).Note!;
        plan.Title.ShouldBe("Answer plan");
        RichTextJson.Parse(plan.TextContent)!.Content.Single().Content!.Count.ShouldBe(3);

        var (book, bookTest) = New(MaterialType.book);
        MaterialTemplates.Apply(book, bookTest, MaterialTemplate.BookChapter, "nb", Now).Note!.Title.ShouldBe("Kapittel 1");
    }

    [Theory]
    [InlineData("nb", "uk", "nb")]
    [InlineData(null, "uk", "uk")]
    [InlineData("de", null, "en-GB")]
    [InlineData(null, null, "en-GB")]
    public void Texts_AreInTheRequestedLanguage_ThenTheProfiles(string? requested, string? profile, string expected)
    {
        MaterialTemplates.LanguageOf(requested, profile).ShouldBe(expected);
    }
}
