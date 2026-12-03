using Api.Common;
using Application.DTOs.Material;
using Application.Interfaces;

namespace Api.Endpoints;

public static class MaterialEndpoints
{
    public static void MapMaterialEndpoints(this WebApplication app)
    {
        // The same for everyone: what each kind of material starts with and opens on
        app.MapGet("api/material-types", (IMaterialService service) => TypedResults.Ok(service.GetTypes()))
            .RequireAuthorization()
            .RequireRateLimiting("api");

        var materialGroup = app.MapGroup("api/materials")
            .RequireAuthorization()
            .RequireRateLimiting("api");

        materialGroup.MapGet("/", GetAllMaterials);
        materialGroup.MapGet("/{materialId:guid}", GetMaterial);
        materialGroup.MapGet("/stats/data", GetStatisticalData);
        materialGroup.MapPost("/", CreateMaterial);
        // An article from a link: the server fetches the page, so it has a small window of its own
        materialGroup.MapPost("/import-url", ImportFromUrl)
            .RequireRateLimiting("import");
        materialGroup.MapPatch("/{materialId:guid}", UpdateMaterial)
            .WithBodyLimit(RequestLimits.MaterialBodyBytes);
        materialGroup.MapPut("/{materialId:guid}/deadline", SetDeadline);
        materialGroup.MapGet("/{materialId:guid}/deadline-plan", GetDeadlinePlan);
        materialGroup.MapPost("/{materialId:guid}/tags/{tagId:guid}", AddTagToMaterial);
        // The material's podcast, with a fresh link to its audio; 204 when there is none yet
        materialGroup.MapGet("/{materialId:guid}/podcast", GetPodcast);
        materialGroup.MapGet("/{materialId:guid}/video", GetVideo);
        materialGroup.MapDelete("/{materialId:guid}/tags/{tagId:guid}", DeleteTagFromMaterial);
        materialGroup.MapDelete("/{materialId:guid}", DeleteMaterial);
        materialGroup.MapPost("/{materialId:guid}/unlock", UnlockMaterial);
        
        // includeContent=false leaves out material and note content: the list stays small however
        // much is written. Without the parameter the full list is returned, as older clients expect
        static async Task<IResult> GetAllMaterials(IMaterialService service, bool includeContent = true)
        {
            var result = includeContent
                ? await service.GetAllAsync()
                : await service.GetListAsync();
            
            return TypedResults.Ok(result);
        };

        static async Task<IResult> GetMaterial(Guid materialId, IMaterialService service)
        {
            var result = await service.GetByIdAsync(materialId);
            
            if (result is null) return TypedResults.NotFound();
            
            return TypedResults.Ok(result);
        };

        static async Task<IResult> SetDeadline(Guid materialId, MaterialDeadlineDto dto, IDeadlineService service) =>
            await service.SetAsync(materialId, dto.Deadline) ? TypedResults.NoContent() : TypedResults.NotFound();

        // Ok with null for a material without a deadline: that is an answer, not an error
        static async Task<IResult> GetDeadlinePlan(Guid materialId, IDeadlineService service) =>
            TypedResults.Ok(await service.GetPlanAsync(materialId));

        static async Task<IResult> ImportFromUrl(
            MaterialImportDto dto,
            IMaterialImportService service,
            CancellationToken cancellationToken)
        {
            var result = await service.ImportAsync(dto, cancellationToken);

            return TypedResults.Created($"/api/materials/{result.Material.Id}", result);
        }

        static async Task<IResult> CreateMaterial(MaterialCreateDto materialCreateDto, IMaterialService service)
        {
            var result = await service.CreateAsync(materialCreateDto);
            
            return TypedResults.Created($"/api/materials/{result.Id}", result);
        };

        static async Task<IResult> UpdateMaterial(Guid materialId, MaterialUpdateDto materialUpdateDto, IMaterialService service)
        {
            var result = await service.UpdateAsync(materialId, materialUpdateDto);

            if (result is null) return TypedResults.NotFound();

            return TypedResults.Ok(result);
        }
        
        static async Task<IResult> GetPodcast(Guid materialId, IPodcastService service)
        {
            var result = await service.GetAsync(materialId);

            return result is null ? TypedResults.NoContent() : TypedResults.Ok(result);
        }

        static async Task<IResult> GetVideo(Guid materialId, IVideoService service)
        {
            var result = await service.GetAsync(materialId);

            return result is null ? TypedResults.NoContent() : TypedResults.Ok(result);
        }

        static async Task<IResult> AddTagToMaterial(Guid materialId, Guid tagId, IMaterialService service)
        {
            var result = await service.AddTagToMaterialAsync(materialId, tagId);

            if (result is null)
            {
                return TypedResults.NotFound();
            }

            return TypedResults.Ok(result);
        }
        
        static async Task<IResult> DeleteTagFromMaterial(Guid materialId, Guid tagId, IMaterialService service)
        {
            var result = await service.DeleteTagFromMaterialAsync(materialId, tagId);

            if (result is null)
            {
                return TypedResults.NotFound();
            }

            return TypedResults.Ok(result);
        }
        
        static async Task<IResult> UnlockMaterial(Guid materialId, MaterialUnlockDto dto, IMaterialService service) =>
            await service.UnlockAsync(materialId, dto) is { } material ? TypedResults.Ok(material) : TypedResults.NotFound();

        static async Task<IResult> DeleteMaterial(Guid materialId, IMaterialService service)
        {
            bool result = await service.DeleteAsync(materialId);
            
            if (result) return TypedResults.NoContent();
            
            return TypedResults.NotFound();
        }

        static async Task<IResult> GetStatisticalData(IMaterialService service)
        {
            var result = await service.GetStatisticsAsync();
            
            return TypedResults.Json(result);
        };
    }
}