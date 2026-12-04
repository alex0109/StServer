using Application.Interfaces;
using Application.Telegram;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Shouldly;

namespace UnitTests.Telegram;

public class TelegramWebhookAddressTests
{
    [Fact]
    public void Azure_host_name_gives_the_api_webhook()
    {
        TelegramWebhookAddress.Resolve(null, "app-abc.canadacentral-01.azurewebsites.net")
            .ShouldBe("https://app-abc.canadacentral-01.azurewebsites.net/api/telegram/webhook");
    }

    [Fact]
    public void Explicit_address_wins_over_the_host()
    {
        TelegramWebhookAddress.Resolve(" https://api.example.com/api/telegram/webhook ", "app.azurewebsites.net")
            .ShouldBe("https://api.example.com/api/telegram/webhook");
    }

    [Theory]
    [InlineData("http://api.example.com/api/telegram/webhook")]
    [InlineData("api.example.com/api/telegram/webhook")]
    [InlineData("https://user:pass@api.example.com/api/telegram/webhook")]
    public void Explicit_address_must_be_plain_https(string url)
    {
        // A wrong explicit address never falls back to the host: the mistake must be seen, not guessed around
        TelegramWebhookAddress.Resolve(url, "app.azurewebsites.net").ShouldBeNull();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("localhost")]
    [InlineData("https://app.azurewebsites.net")]
    [InlineData("app.azurewebsites.net/path")]
    [InlineData("app.azurewebsites.net:8080")]
    public void No_usable_host_registers_nothing(string? host)
    {
        TelegramWebhookAddress.Resolve(null, host).ShouldBeNull();
    }
}

public class TelegramWebhookRegistrarTests
{
    private const string Url = "https://app.azurewebsites.net/api/telegram/webhook";

    private readonly Mock<ITelegramClient> _client = new();

    private TelegramWebhookRegistrar Registrar(int retries = 2) =>
        new(_client.Object, NullLogger<TelegramWebhookRegistrar>.Instance, Enumerable.Repeat(TimeSpan.Zero, retries).ToList());

    [Fact]
    public async Task Registers_the_address()
    {
        _client.SetupGet(x => x.IsConfigured).Returns(true);
        _client.Setup(x => x.SetWebhookAsync(Url, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        (await Registrar().RegisterAsync(Url)).ShouldBeTrue();
        _client.Verify(x => x.SetWebhookAsync(Url, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Retries_until_Telegram_takes_it()
    {
        _client.SetupGet(x => x.IsConfigured).Returns(true);
        _client.SetupSequence(x => x.SetWebhookAsync(Url, It.IsAny<CancellationToken>()))
            .ReturnsAsync(false)
            .ReturnsAsync(true);

        (await Registrar().RegisterAsync(Url)).ShouldBeTrue();
        _client.Verify(x => x.SetWebhookAsync(Url, It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Fact]
    public async Task Gives_up_after_the_retries()
    {
        _client.SetupGet(x => x.IsConfigured).Returns(true);
        _client.Setup(x => x.SetWebhookAsync(Url, It.IsAny<CancellationToken>())).ReturnsAsync(false);

        (await Registrar(retries: 2).RegisterAsync(Url)).ShouldBeFalse();
        _client.Verify(x => x.SetWebhookAsync(Url, It.IsAny<CancellationToken>()), Times.Exactly(3));
    }

    [Fact]
    public async Task Nothing_without_an_address()
    {
        _client.SetupGet(x => x.IsConfigured).Returns(true);

        (await Registrar().RegisterAsync(null)).ShouldBeFalse();
        _client.Verify(x => x.SetWebhookAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Nothing_without_a_configured_bot()
    {
        _client.SetupGet(x => x.IsConfigured).Returns(false);

        (await Registrar().RegisterAsync(Url)).ShouldBeFalse();
        _client.Verify(x => x.SetWebhookAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
