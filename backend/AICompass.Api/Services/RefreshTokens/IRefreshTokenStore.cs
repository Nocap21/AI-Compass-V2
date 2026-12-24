using AICompass.Api.Models;

namespace AICompass.Api.Services.RefreshTokens;

public enum RefreshTokenRotationWriteStatus
{
    Rotated,
    ConcurrencyConflict,
}

public interface IRefreshTokenStore
{
    Task AddAsync(RefreshToken token, CancellationToken cancellationToken);

    Task<RefreshToken?> FindByTokenHashAsync(byte[] tokenHash, CancellationToken cancellationToken);

    Task<bool> IsFamilyConsistentAsync(
        string userId,
        Guid familyId,
        DateTimeOffset familyExpiresAt,
        CancellationToken cancellationToken);

    Task<RefreshTokenRotationWriteStatus> TryConsumeAndAddSuccessorAsync(
        Guid predecessorId,
        byte[] expectedRowVersion,
        RefreshToken successor,
        DateTimeOffset now,
        CancellationToken cancellationToken);

    Task<int> RevokeActiveFamilyAsync(
        string userId,
        Guid familyId,
        DateTimeOffset now,
        string reason,
        CancellationToken cancellationToken);

    Task<int> RevokeAllForUserAsync(
        string userId,
        DateTimeOffset now,
        string reason,
        CancellationToken cancellationToken);
}
