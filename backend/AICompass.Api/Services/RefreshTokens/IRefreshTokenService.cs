namespace AICompass.Api.Services.RefreshTokens;

public interface IRefreshTokenService
{
    Task<RefreshTokenOperationResult> CreateFamilyAsync(string userId, CancellationToken cancellationToken = default);

    Task<RefreshTokenOperationResult> RotateAsync(string? presentedToken, CancellationToken cancellationToken = default);

    Task LogoutAsync(string? presentedToken, CancellationToken cancellationToken = default);

    Task<bool> RevokeFamilyAsync(
        string userId,
        Guid familyId,
        string reason,
        CancellationToken cancellationToken = default);

    Task<int> RevokeAllForUserAsync(
        string userId,
        string reason,
        CancellationToken cancellationToken = default);
}
