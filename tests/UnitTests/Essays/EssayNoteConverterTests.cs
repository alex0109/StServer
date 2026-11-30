using System.Text.Json;
using Application.Essays;
using Application.Interfaces;
using Domain.Utility.Essay;
using Shouldly;
using LegacyReview = Application.Essays.EssayReview;
using LegacyCorrection = Application.Essays.EssayCorrection;

namespace UnitTests.Essays;

public class EssayNoteConverterTests
{
    private static readonly DateTime Now = new(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);

    private static JsonDocument Doc(params string[] paragraphs) => JsonDocument.Parse(JsonSerializer.Serialize(new
    {
        type = "doc",
        content = paragraphs.Select(p => new
        {
            type = "paragraph",
            content = new object[] { new { type = "text", text = p, marks = new[] { new { type = "bold" } } } },
        }),
    }));

    private static EssayNoteRow Note(JsonDocument? text, string? format = null, JsonDocument? review = null, DateTime? updatedAt = null) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "Min dag", text, "Skriv om dagen din.", format, review,
            Now.AddDays(-10), updatedAt ?? Now.AddDays(-5));

    private static JsonDocument Review(int wordCount, params (string Original, string Fix)[] corrections) =>
        EssayRules.ToDocument(new LegacyReview
        {
            Score = 64,
            Criteria = [new EssayCriterionScore(EssayCriterion.Grammar, 64, "Ok.")],
            Strengths = ["Klar"],
            Improvements = ["Mer variasjon"],
            Corrections = corrections.Select(x => new LegacyCorrection(x.Original, x.Fix, "Fordi.", EssayCorrectionCategory.Grammar)).ToList(),
            WordCount = wordCount,
            Language = "uk",
            IsTextTruncated = false,
            CheckedAt = Now.AddDays(-5),
            Format = "Norskprove/B1/Essay",
            ExamResult = "B1",
        });

    [Fact]
    public void EveryCharacterOfTheText_IsKept_FormattingIsNot()
    {
        var note = Note(Doc("Jeg står opp klokka sju.", "Så drikker jeg kaffe — alltid!"));

        var essay = EssayNoteConverter.Convert(note, "Norwegian", Now)!.Essay;

        var draft = essay.Drafts.Single();
        draft.Text.ShouldBe("Jeg står opp klokka sju.\nSå drikker jeg kaffe — alltid!");
        draft.WordCount.ShouldBe(10);
        draft.Version.ShouldBe(1);
        draft.SubmittedAt.ShouldBeNull();
        essay.Title.ShouldBe("Min dag");
        essay.Task.ShouldBe("Skriv om dagen din.");
        essay.Language.ShouldBe("nb");
        essay.LegacyNoteId.ShouldBe(note.Id);
        essay.MaterialId.ShouldBe(note.MaterialId);
        essay.Status.ShouldBe(EssayStatus.Draft);
    }

    [Fact]
    public void ExamFormat_SetsLanguageLevelKindAndTargets()
    {
        var essay = EssayNoteConverter.Convert(Note(Doc("Hello there."), "Ielts/B2/Essay"), "Norwegian", Now)!.Essay;

        essay.Language.ShouldBe("en-GB");
        essay.Level.ShouldBe("B2");
        essay.TaskType.ShouldBe(EssayTaskType.Essay);
        essay.Format.ShouldBe("Ielts/B2/Essay");
        essay.MinWords.ShouldBe(250);
        essay.TimeLimitMinutes.ShouldBe(40);
    }

    [Fact]
    public void UnknownLanguage_StaysEmpty_ForTheUserToChoose()
    {
        EssayNoteConverter.Convert(Note(Doc("Text.")), null, Now)!.Essay.Language.ShouldBeNull();
    }

    [Fact]
    public void LastCheck_BecomesAReviewOfASubmittedDraft_WithMarkedCorrections()
    {
        var note = Note(Doc("Jeg liker ikke kaffe fordi den er bitter og jeg drikker te."),
            "Norskprove/B1/Essay", Review(12, ("liker ikke", "liker ikke"), ("fordi den er", "fordi den er"), ("finnes ikke", "x")));

        var conversion = EssayNoteConverter.Convert(note, null, Now)!;

        conversion.HasReview.ShouldBeTrue();
        conversion.Anchored.ShouldBe(2);
        conversion.Unanchored.ShouldBe(1);
        var draft = conversion.Essay.Drafts.Single();
        draft.SubmittedAt.ShouldNotBeNull();
        draft.TextHash.ShouldBe(EssayText.Hash(draft.Text));
        conversion.Essay.Status.ShouldBe(EssayStatus.Reviewed);

        var review = draft.Reviews.Single();
        review.IsLegacy.ShouldBeTrue();
        review.IsOutdated.ShouldBeFalse();
        review.OverallScore.ShouldBe(64);
        review.ExamResult.ShouldBe("B1");
        review.Corrections.Count.ShouldBe(3);
        var first = review.Corrections.Single(x => x.Position == 0);
        draft.Text[first.StartOffset!.Value..first.EndOffset!.Value].ShouldBe("liker ikke");
        review.Corrections.Single(x => x.Position == 2).StartOffset.ShouldBeNull();
    }

    [Fact]
    public void TextChangedAfterTheCheck_MarksTheReviewOutdated()
    {
        var note = Note(Doc("Kort tekst nå."), null, Review(40));

        var review = EssayNoteConverter.Convert(note, null, Now)!.Essay.Drafts.Single().Reviews.Single();

        review.IsOutdated.ShouldBeTrue();
    }

    [Fact]
    public void UnreadableText_MakesNoEssay()
    {
        var broken = JsonDocument.Parse("""{"type":"doc","content":[{"type":"paragraph","content":"oops","text":"words here"}]}""");

        EssayNoteConverter.Convert(Note(broken), null, Now).ShouldBeNull();
    }

    [Fact]
    public void EmptyNote_MakesAnEmptyDraft()
    {
        EssayNoteConverter.Convert(Note(null), null, Now)!.Essay.Drafts.Single().Text.ShouldBe("");
    }

    [Fact]
    public void OnlyAnUntouchedEssay_IsCopiedAgain()
    {
        var essay = EssayNoteConverter.Convert(Note(Doc("Først.")), null, Now)!.Essay;
        EssayNoteConverter.CanRefresh(essay).ShouldBeTrue();

        var fresh = EssayNoteConverter.Convert(Note(Doc("Først og så mer."), null, Review(4, ("mer", "mere"))), null, Now)!.Essay;
        EssayNoteConverter.Refresh(essay, fresh);
        essay.Drafts.Single().Text.ShouldBe("Først og så mer.");
        essay.Drafts.Single().Reviews.Single().DraftId.ShouldBe(essay.Drafts.Single().Id);

        essay.Drafts.Single().Version = 2;
        EssayNoteConverter.CanRefresh(essay).ShouldBeFalse();
    }
}

public class MaterialCopyEssayTests
{
    [Fact]
    public void CopiedMaterial_GetsItsEssayNotesAsEssays_WithoutTheOwnersCheck()
    {
        var now = new DateTime(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
        var source = new Domain.Entities.Material
        {
            Id = Guid.NewGuid(), UserId = Guid.NewGuid(), Title = "Skriving", Type = Domain.Utility.Material.MaterialType.practice,
            Status = Domain.Utility.Material.MaterialStatus.inprocess, IsActive = true, CreatedAt = now,
        };
        source.Notes.Add(new Domain.Entities.Note
        {
            Id = Guid.NewGuid(), UserId = source.UserId, MaterialId = source.Id, Title = "Brev", Type = Domain.Utility.Note.NoteType.essay,
            TextContent = System.Text.Json.JsonDocument.Parse("""{"type":"doc","content":[{"type":"paragraph","content":[{"type":"text","text":"Hei Kari!"}]}]}"""),
            EssayTask = "Skriv til Kari.", EssayFormat = "Norskprove/A2/Letter",
            EssayReview = System.Text.Json.JsonDocument.Parse("{}"), CreatedAt = now, UpdatedAt = now,
        });
        var newOwner = Guid.NewGuid();

        var copy = Application.Mappers.MaterialCopyMapper.Copy(source, newOwner, now);

        var essay = copy.Essays.Single();
        essay.UserId.ShouldBe(newOwner);
        essay.MaterialId.ShouldBe(copy.Id);
        essay.LegacyNoteId.ShouldBe(copy.Notes.Single().Id);
        essay.Language.ShouldBe("nb");
        essay.Drafts.Single().Text.ShouldBe("Hei Kari!");
        essay.Drafts.Single().Reviews.ShouldBeEmpty();
    }
}
