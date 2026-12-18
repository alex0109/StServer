using System.Text.Json;
using Api.Common;
using Application.DTOs.Stuart;
using Application.Interfaces;
using Application.Stuart;
using Microsoft.AspNetCore.Http.Features;

namespace Api.Endpoints;

// Stuart, the study companion. The user comes only from the token; the client sends one new message and the
// conversation id, never the history
public static class StuartEndpoints
{
    public static void MapStuartEndpoints(this WebApplication app)
    {
        var stuart = app.MapGroup("api/stuart")
            .RequireAuthorization();

        stuart.MapGet("/state", GetState).RequireRateLimiting("api");
        stuart.MapPost("/conversations", Start).RequireRateLimiting("api");
        stuart.MapDelete("/conversations/{id:guid}", End).RequireRateLimiting("api");
        // Per minute and per day on top of the plan's quota
        stuart.MapPost("/conversations/{id:guid}/messages", Send).RequireRateLimiting("stuart");
        stuart.MapPost("/conversations/{id:guid}/words/{proposalId:guid}", AddWord).RequireRateLimiting("api");
        // Stuart speaking first: once a day at most, and the user's answer and switch
        stuart.MapPost("/initiative", ClaimInitiative).RequireRateLimiting("api");
        stuart.MapPost("/initiative/answer", AnswerInitiative).RequireRateLimiting("api");
        stuart.MapPut("/settings", SaveSettings).RequireRateLimiting("api");

        // The owner's side: accounts Stuart flagged, and lifting a block
        var admin = app.MapGroup("api/admin/stuart")
            .RequireAuthorization(AdminAccess.Policy)
            .RequireRateLimiting("api");
        admin.MapGet("/flagged", Flagged);
        admin.MapPost("/users/{userId:guid}/unblock", Unblock);
    }

    private static async Task<IResult> GetState(IStuartChatService chat) =>
        TypedResults.Ok(await chat.GetStateAsync());

    private static async Task<IResult> Start(StuartStartDto? dto, IStuartChatService chat) =>
        TypedResults.Ok(await chat.StartAsync(dto ?? new StuartStartDto()));

    private static IResult End(Guid id, IStuartChatService chat)
    {
        chat.End(id);
        return TypedResults.NoContent();
    }

    private static async Task<IResult> ClaimInitiative(StuartInitiativeRequestDto dto, IStuartInitiativeService initiative) =>
        await initiative.ClaimAsync(dto) is { } invitation ? TypedResults.Ok(invitation) : TypedResults.NoContent();

    private static async Task<IResult> AnswerInitiative(StuartInitiativeAnswerDto dto, IStuartInitiativeService initiative)
    {
        await initiative.AnswerAsync(dto.Accepted);
        return TypedResults.NoContent();
    }

    private static async Task<IResult> SaveSettings(StuartSettingsDto dto, IStuartInitiativeService initiative)
    {
        await initiative.SetInitiativesAsync(dto.Initiatives);
        return TypedResults.NoContent();
    }

    private static async Task<IResult> Flagged(IStuartAdminService admin, CancellationToken cancellationToken, int take = 100) =>
        TypedResults.Ok(await admin.ListFlaggedAsync(Math.Clamp(take, 1, 500), cancellationToken));

    private static async Task<IResult> Unblock(Guid userId, IStuartAdminService admin) =>
        await admin.UnblockAsync(userId) ? TypedResults.NoContent() : TypedResults.NotFound();

    private static async Task<IResult> AddWord(Guid id, Guid proposalId, StuartAddWordDto dto, IStuartChatService chat) =>
        TypedResults.Ok(await chat.AddWordAsync(id, proposalId, dto));

    // Checks fail with a status code before streaming starts; after that, failures are events
    private static async Task Send(Guid id, StuartMessageDto dto, IStuartChatService chat, HttpContext context)
    {
        await using var reply = await chat.BeginReplyAsync(id, dto);

        context.Response.ContentType = "text/event-stream";
        context.Response.Headers.CacheControl = "no-cache, no-transform";
        context.Response.Headers["X-Accel-Buffering"] = "no";
        context.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

        await chat.RunReplyAsync(reply, new ServerSentEvents(context.Response, context.RequestAborted), context.RequestAborted);
    }

    private sealed class ServerSentEvents : IStuartEventSink
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        private readonly HttpResponse _response;
        private readonly CancellationToken _aborted;

        public ServerSentEvents(HttpResponse response, CancellationToken aborted)
        {
            _response = response;
            _aborted = aborted;
        }

        public async Task SendAsync(string type, object data)
        {
            // JSON has no raw new lines, so one data line holds the whole event
            await _response.WriteAsync($"event: {type}\ndata: {JsonSerializer.Serialize(data, Json)}\n\n", _aborted);
            await _response.Body.FlushAsync(_aborted);
        }
    }
}
