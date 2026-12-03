using System.Text.Json;
using Application.Telegram;
using Shouldly;

namespace UnitTests.Telegram;

public class TelegramUpdateParserTests
{
    private static TelegramIncoming? Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return TelegramUpdateParser.Parse(document.RootElement);
    }

    [Fact]
    public void PrivateMessage_IsReadWithItsLanguage()
    {
        var incoming = Parse("""
            {"update_id": 10, "message": {"message_id": 1, "from": {"id": 77, "language_code": "uk"},
              "chat": {"id": 77, "type": "private"}, "text": " /start abc "}}
            """);

        incoming.ShouldNotBeNull();
        incoming.UpdateId.ShouldBe(10);
        incoming.Kind.ShouldBe(TelegramIncomingKind.Message);
        incoming.ChatId.ShouldBe(77);
        incoming.Text.ShouldBe("/start abc");
        incoming.LanguageCode.ShouldBe("uk");
    }

    [Theory]
    [InlineData("group")]
    [InlineData("supergroup")]
    [InlineData("channel")]
    public void GroupsAndChannels_AreIgnored(string type)
    {
        Parse($$$"""{"update_id": 11, "message": {"chat": {"id": -5, "type": "{{{type}}}"}, "text": "/today"}}""").ShouldBeNull();
    }

    [Fact]
    public void MessagesWithoutText_AndUnknownUpdates_AreIgnored()
    {
        Parse("""{"update_id": 12, "message": {"chat": {"id": 1, "type": "private"}, "sticker": {}}}""").ShouldBeNull();
        Parse("""{"update_id": 13, "edited_message": {"chat": {"id": 1, "type": "private"}, "text": "x"}}""").ShouldBeNull();
        Parse("""{"message": {"chat": {"id": 1, "type": "private"}, "text": "x"}}""").ShouldBeNull();
    }

    [Fact]
    public void Callback_KeepsItsIdAndData()
    {
        var incoming = Parse("""
            {"update_id": 14, "callback_query": {"id": "cb1", "data": "move:abc", "from": {"id": 3},
              "message": {"chat": {"id": 3, "type": "private"}}}}
            """);

        incoming!.Kind.ShouldBe(TelegramIncomingKind.Callback);
        incoming.CallbackId.ShouldBe("cb1");
        incoming.CallbackData.ShouldBe("move:abc");
    }

    [Fact]
    public void BlockingTheBot_IsAMemberStatus()
    {
        var incoming = Parse("""
            {"update_id": 15, "my_chat_member": {"chat": {"id": 4, "type": "private"},
              "new_chat_member": {"status": "kicked"}}}
            """);

        incoming!.Kind.ShouldBe(TelegramIncomingKind.MemberStatus);
        incoming.MemberStatus.ShouldBe("kicked");
    }

    [Theory]
    [InlineData("/start abc", "start", "abc")]
    [InlineData("/today@studytracker_bot", "today", null)]
    [InlineData("/STREAK", "streak", null)]
    [InlineData("/start   ", "start", null)]
    public void Command_IsSplitFromItsArgument(string text, string command, string? argument)
    {
        TelegramUpdateParser.Command(text).ShouldBe((command, argument));
    }

    [Theory]
    [InlineData("hello")]
    [InlineData("/")]
    [InlineData("")]
    [InlineData(null)]
    public void PlainText_IsNoCommand(string? text)
    {
        TelegramUpdateParser.Command(text).ShouldBeNull();
    }
}
