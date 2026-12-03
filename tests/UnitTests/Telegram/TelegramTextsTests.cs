using System.Text.Json;
using Application.DTOs.Notification;
using Application.Telegram;
using Domain.Utility.Notification;
using Shouldly;

namespace UnitTests.Telegram;

public class TelegramTextsTests
{
    private const string App = "https://studytracker.test/";

    [Theory]
    [InlineData("uk", "uk")]
    [InlineData("no", "nb")]
    [InlineData("nn", "nb")]
    [InlineData("nb", "nb")]
    [InlineData("de", "en-GB")]
    [InlineData(null, "en-GB")]
    public void TelegramLanguage_MapsToTheApps(string? code, string language)
    {
        TelegramTexts.LanguageOf(code).ShouldBe(language);
    }

    [Fact]
    public void MoveButton_CarriesTheTokenId_AndNothingElseIsAccepted()
    {
        var id = Guid.NewGuid();

        TelegramTexts.MoveTokenId(TelegramTexts.MoveData(id)).ShouldBe(id);
        TelegramTexts.MoveData(id).Length.ShouldBeLessThanOrEqualTo(64);
        TelegramTexts.MoveTokenId("move:not-a-guid").ShouldBeNull();
        TelegramTexts.MoveTokenId($"other:{id:N}").ShouldBeNull();
        TelegramTexts.MoveTokenId(null).ShouldBeNull();
    }

    [Fact]
    public void Reminder_IsTheEmailsWords_WithAButtonIntoTheApp()
    {
        var data = JsonSerializer.SerializeToDocument(new DailyReviewData(3, 0, [], 2), new JsonSerializerOptions(JsonSerializerDefaults.Web));

        var message = TelegramTexts.FromNotification("uk", App, NotificationType.DailyReview, data);

        message.ShouldNotBeNull();
        message.Text.ShouldContain("3 слова");
        message.Buttons.Single().Url.ShouldBe("https://studytracker.test/app");
    }

    [Fact]
    public void BrokenOrUnknownReminder_IsNotSent()
    {
        var broken = JsonDocument.Parse("""{"dueWords": "many"}""");

        TelegramTexts.FromNotification("uk", App, NotificationType.DailyReview, broken).ShouldBeNull();
        TelegramTexts.FromNotification("uk", App, (NotificationType)99, broken).ShouldBeNull();
    }

    [Theory]
    [InlineData("uk")]
    [InlineData("nb")]
    [InlineData("en-GB")]
    public void EveryReply_HasText_InEachLanguage(string language)
    {
        var messages = new[]
        {
            TelegramTexts.Welcome(language, App), TelegramTexts.Linked(language, App), TelegramTexts.AlreadyLinked(language, App),
            TelegramTexts.LinkExpired(language, App), TelegramTexts.ChatTaken(language, Guid.NewGuid()),
            TelegramTexts.NotLinked(language, App), TelegramTexts.Stopped(language, App), TelegramTexts.Settings(language, App),
            TelegramTexts.Help(language),
        };

        messages.ShouldAllBe(x => x.Text.Length > 10 && x.Text.Length < 4096);
        messages.SelectMany(x => x.Buttons).Where(x => x.Url != null).ShouldAllBe(x => x.Url!.StartsWith("https://studytracker.test/"));
    }

    [Fact]
    public void Tokens_AreLongRandomAndUrlSafe_AndOnlyTheirHashIsKept()
    {
        var tokens = Enumerable.Range(0, 50).Select(_ => TelegramTokens.New()).ToList();

        tokens.Distinct().Count().ShouldBe(50);
        tokens.ShouldAllBe(x => x.Length == 43 && x.All(c => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_'));
        TelegramTokens.Hash(tokens[0]).Length.ShouldBe(64);
        TelegramTokens.Hash(tokens[0]).ShouldBe(TelegramTokens.Hash(tokens[0]));
    }
}
