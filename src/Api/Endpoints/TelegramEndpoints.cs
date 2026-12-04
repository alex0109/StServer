using Application.Interfaces;

namespace Api.Endpoints;

public static class TelegramEndpoints
{
    // Updates are small; a large body is not Telegram
    private const int MaxUpdateBytes = 256 * 1024;
    private const string SecretHeader = "X-Telegram-Bot-Api-Secret-Token";

    public static void MapTelegramEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("api/telegram")
            .RequireAuthorization()
            .RequireRateLimiting("api");

        group.MapGet("/", Get);
        group.MapPost("/link", CreateLink);
        group.MapDelete("/", Unlink);

        // Called by Telegram: no user, the secret header is the authentication
        app.MapPost(Application.Telegram.TelegramWebhookAddress.Path, Webhook)
            .AllowAnonymous()
            .RequireRateLimiting("webhook");

        static async Task<IResult> Get(ITelegramLinkService service) => TypedResults.Ok(await service.GetAsync());

        static async Task<IResult> CreateLink(ITelegramLinkService service) => TypedResults.Ok(await service.CreateLinkAsync());

        static async Task<IResult> Unlink(ITelegramLinkService service)
        {
            await service.UnlinkAsync();
            return TypedResults.NoContent();
        }

        static async Task<IResult> Webhook(HttpRequest request, ITelegramWebhookService service)
        {
            if (request.ContentLength > MaxUpdateBytes) return TypedResults.StatusCode(StatusCodes.Status413PayloadTooLarge);

            using var buffer = new MemoryStream();
            await request.Body.CopyToAsync(buffer);
            if (buffer.Length > MaxUpdateBytes) return TypedResults.StatusCode(StatusCodes.Status413PayloadTooLarge);

            var outcome = await service.ReceiveAsync(request.Headers[SecretHeader].ToString(), buffer.ToArray());

            return outcome switch
            {
                TelegramWebhookOutcome.NotConfigured => TypedResults.NotFound(),
                TelegramWebhookOutcome.BadSecret => TypedResults.Unauthorized(),
                // Repeats and updates the bot doesn't use are answered too, or Telegram keeps sending them
                _ => TypedResults.Ok(),
            };
        }
    }
}
