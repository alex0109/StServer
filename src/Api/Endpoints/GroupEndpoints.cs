using Application.DTOs.Group;
using Application.Interfaces;

namespace Api.Endpoints;

public static class GroupEndpoints
{
    public static void MapGroupEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("api/groups")
            .RequireAuthorization()
            .RequireRateLimiting("api");

        group.MapPost("/", Create);
        group.MapGet("/", List);
        group.MapGet("/{groupId:guid}", Get);
        group.MapPatch("/{groupId:guid}", Update);
        group.MapPost("/{groupId:guid}/invite", RegenerateInvite);
        group.MapDelete("/{groupId:guid}/members/{memberId:guid}", RemoveMember);
        group.MapPost("/{groupId:guid}/members/{memberId:guid}/restore", RestoreMember);
        group.MapPost("/{groupId:guid}/leave", Leave);
        group.MapPost("/{groupId:guid}/members/{memberId:guid}/nudge", Nudge);
        group.MapDelete("/{groupId:guid}", Delete);

        // The invite page is seen before signing in: name, material and the number of members only
        app.MapPost("api/groups/invites/preview", Preview)
            .AllowAnonymous()
            .RequireRateLimiting("invites");

        app.MapPost("api/groups/invites/join", Join)
            .RequireAuthorization()
            .RequireRateLimiting("invites");

        static async Task<IResult> Create(GroupCreateDto dto, IStudyGroupService service) =>
            TypedResults.Ok(await service.CreateAsync(dto));

        static async Task<IResult> List(IStudyGroupService service) => TypedResults.Ok(await service.ListAsync());

        static async Task<IResult> Get(Guid groupId, IStudyGroupService service) =>
            await service.GetAsync(groupId) is { } dto ? TypedResults.Ok(dto) : TypedResults.NotFound();

        static async Task<IResult> Update(Guid groupId, GroupUpdateDto dto, IStudyGroupService service) =>
            await service.UpdateAsync(groupId, dto) is { } result ? TypedResults.Ok(result) : TypedResults.NotFound();

        static async Task<IResult> RegenerateInvite(Guid groupId, IStudyGroupService service) =>
            await service.RegenerateInviteAsync(groupId) is { } dto ? TypedResults.Ok(dto) : TypedResults.NotFound();

        static async Task<IResult> RemoveMember(Guid groupId, Guid memberId, IStudyGroupService service) =>
            await service.RemoveMemberAsync(groupId, memberId) is { } dto ? TypedResults.Ok(dto) : TypedResults.NotFound();

        static async Task<IResult> RestoreMember(Guid groupId, Guid memberId, IStudyGroupService service) =>
            await service.RestoreMemberAsync(groupId, memberId) is { } dto ? TypedResults.Ok(dto) : TypedResults.NotFound();

        static async Task<IResult> Leave(Guid groupId, IStudyGroupService service) =>
            await service.LeaveAsync(groupId) ? TypedResults.NoContent() : TypedResults.NotFound();

        static async Task<IResult> Nudge(Guid groupId, Guid memberId, GroupNudgeDto dto, IStudyGroupService service) =>
            await service.NudgeAsync(groupId, memberId, dto.Phrase) is { } result ? TypedResults.Ok(result) : TypedResults.NotFound();

        static async Task<IResult> Delete(Guid groupId, IStudyGroupService service) =>
            await service.DeleteAsync(groupId) ? TypedResults.NoContent() : TypedResults.NotFound();

        static async Task<IResult> Preview(GroupInviteTokenDto dto, IStudyGroupService service) =>
            await service.PreviewInviteAsync(dto.Token) is { } preview ? TypedResults.Ok(preview) : TypedResults.NotFound();

        static async Task<IResult> Join(GroupInviteTokenDto dto, IStudyGroupService service) =>
            await service.JoinAsync(dto.Token, dto.Nickname) is { } result ? TypedResults.Ok(result) : TypedResults.NotFound();
    }
}
