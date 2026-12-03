using Application.Exceptions;
using Application.Groups;
using Application.Library;
using Domain.Utility.Note;
using Shouldly;
using UnitTests.Library;

namespace UnitTests.Groups;

public class GroupRulesTests
{
    [Fact]
    public void InviteTokens_AreLongRandomAndUrlSafe()
    {
        var tokens = Enumerable.Range(0, 100).Select(_ => GroupRules.NewInviteToken()).ToList();

        tokens.Distinct().Count().ShouldBe(100);
        tokens.ShouldAllBe(x => GroupRules.LooksLikeToken(x));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("short")]
    [InlineData("abcdefghijklmnopqrstu/")]
    [InlineData("abcdefghijklmnopqrstuvw")]
    public void SomethingElse_IsNoToken(string? token)
    {
        GroupRules.LooksLikeToken(token).ShouldBeFalse();
    }

    [Theory]
    [InlineData("  Німецька   B1  ", "Німецька B1")]
    [InlineData("Bad\u0000name​ here", "Badname here")]
    // Left out: the material's title
    [InlineData("   ", "Фотосинтез")]
    [InlineData(null, "Фотосинтез")]
    public void Name_IsCleanedForShowingAsText(string? name, string expected)
    {
        GroupRules.NormalizeName(name, "Фотосинтез").ShouldBe(expected);
    }

    [Fact]
    public void Name_IsCutTo40_AndNeedsTwoCharacters()
    {
        GroupRules.NormalizeName(new string('а', 60), "x").Length.ShouldBe(40);
        Should.Throw<BadRequestException>(() => GroupRules.NormalizeName("я", "я"));
    }

    [Fact]
    public void GroupSnapshot_LeavesTheOwnersEssaysOut()
    {
        var material = LibraryTestData.Material(Guid.NewGuid());
        material.Notes.Add(new Domain.Entities.Note
        {
            Id = Guid.NewGuid(), UserId = material.UserId, MaterialId = material.Id, Title = "My essay", Type = NoteType.essay,
            TextContent = System.Text.Json.JsonDocument.Parse("""{"Type":"doc","Content":[]}"""), CreatedAt = material.CreatedAt,
        });
        LibrarySnapshotMapper.FromMaterial(material).Notes.Any(x => x.Type == NoteType.essay).ShouldBeTrue();

        MaterialSourcePublisher.ForGroup(material).Notes.ShouldNotContain(x => x.Type == NoteType.essay);
    }

    [Fact]
    public void Hash_ChangesWithTheContentOnly()
    {
        var material = LibraryTestData.Material(Guid.NewGuid());
        var first = MaterialSourcePublisher.Hash(MaterialSourcePublisher.ForGroup(material));

        MaterialSourcePublisher.Hash(MaterialSourcePublisher.ForGroup(material)).ShouldBe(first);

        material.Questions.First().Title = "Changed by the owner";
        MaterialSourcePublisher.Hash(MaterialSourcePublisher.ForGroup(material)).ShouldNotBe(first);
    }

    [Theory]
    [InlineData(GroupRefusal.Removed, "removed")]
    [InlineData(GroupRefusal.Full, "full")]
    [InlineData(GroupRefusal.NicknameRequired, "nickname_required")]
    [InlineData(GroupRefusal.TooBigForCollective, "too_big_for_collective")]
    [InlineData(GroupRefusal.TooManyGroups, "too_many_groups")]
    [InlineData(GroupRefusal.NotOwnMaterial, "not_own_material")]
    [InlineData(GroupRefusal.AlreadyNudged, "already_nudged")]
    [InlineData(GroupRefusal.AlreadyStudied, "already_studied")]
    [InlineData(GroupRefusal.NudgesOff, "nudges_off")]
    [InlineData(GroupRefusal.TooManyNudges, "too_many_nudges")]
    public void Refusals_HaveCodesForTheApp(GroupRefusal refusal, string code)
    {
        new GroupRefusedException(refusal, "x").Code.ShouldBe(code);
    }
}
