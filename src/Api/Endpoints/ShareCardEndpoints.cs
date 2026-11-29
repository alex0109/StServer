using Application.DTOs.ShareCard;
using Application.Interfaces;

namespace Api.Endpoints;

public static class ShareCardEndpoints
{
    public static void MapShareCardEndpoints(this WebApplication app)
    {
        var cards = app.MapGroup("api/cards")
            .RequireAuthorization()
            .RequireRateLimiting("api");

        cards.MapPost("/", Create);
        cards.MapPost("/preview", Preview);
        cards.MapGet("/", GetAll);
        cards.MapDelete("/{id:guid}", Revoke);

        // The frozen snapshot behind a public card page and its image; anyone with the link may ask
        app.MapGet("api/cards/public/{slug}", GetPublic)
            .AllowAnonymous()
            .RequireRateLimiting("public-card");

        static async Task<IResult> Create(ShareCardCreateDto dto, IShareCardService service)
        {
            var result = await service.CreateAsync(dto);

            if (result is null) return TypedResults.NotFound();

            return TypedResults.Created($"/api/cards/{result.Id}", result);
        }

        static async Task<IResult> Preview(ShareCardCreateDto dto, IShareCardService service)
        {
            var result = await service.PreviewAsync(dto);

            if (result is null) return TypedResults.NotFound();

            return TypedResults.Ok(result);
        }

        static async Task<IResult> GetAll(IShareCardService service)
        {
            var result = await service.GetAllAsync();

            if (result is null) return TypedResults.NotFound();

            return TypedResults.Ok(result);
        }

        static async Task<IResult> Revoke(Guid id, IShareCardService service)
        {
            if (await service.RevokeAsync(id)) return TypedResults.NoContent();

            return TypedResults.NotFound();
        }

        static async Task<IResult> GetPublic(string slug, IShareCardService service)
        {
            var result = await service.GetPublicAsync(slug);

            if (result is null) return TypedResults.NotFound();

            return TypedResults.Ok(result);
        }
    }
}
