using Application.DTOs.Profile;

namespace Application.Interfaces;

public interface IUserProfileService
{
    Task<ProfileDto> GetAsync();

    Task<ProfileDto> UpdateAsync(ProfileUpdateDto dto);

    // The nickname of the first library request becomes the profile's, a set one stays
    Task RememberNicknameAsync(Guid userId, string nickname);

    // Resolved code AI explanations are written in for the user
    Task<string> GetExplanationLanguageAsync(Guid userId);

    // Resolved code essay feedback is written in: the explanation language, never the language of the essay itself
    Task<string> GetEssayFeedbackLanguageAsync(Guid userId);
    // The user's code for "join" links, made the first time it is needed
    Task<string> GetReferralCodeAsync(Guid userId);
}
