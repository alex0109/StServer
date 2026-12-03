using Application.DTOs.Material;

namespace Application.Interfaces;

public interface IMaterialService
{
    Task<List<MaterialResponseDto>> GetAllAsync();
    // Without material and note content, for lists
    Task<List<MaterialResponseDto>> GetListAsync();

    Task<MaterialResponseDto?> GetByIdAsync(Guid materialId);

    Task<MaterialCreateResponseDto> CreateAsync(MaterialCreateDto dto);
    // What each kind of material starts with and opens on
    IReadOnlyList<MaterialTypeInfoDto> GetTypes();

    Task<MaterialResponseDto?> UpdateAsync(Guid materialId, MaterialUpdateDto dto);

    Task<bool> DeleteAsync(Guid materialId);

    Task<MaterialStatisticsDto> GetStatisticsAsync();
    
    Task<MaterialResponseDto?> AddTagToMaterialAsync(Guid materialId, Guid tagId);
    
    Task<MaterialResponseDto?> DeleteTagFromMaterialAsync(Guid materialId, Guid tagId);

    // Makes a locked library copy the user's own for good: everything editable, no more updates
    Task<MaterialResponseDto?> UnlockAsync(Guid materialId, MaterialUnlockDto dto);

}