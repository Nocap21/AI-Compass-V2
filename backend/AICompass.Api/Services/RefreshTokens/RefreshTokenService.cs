using AICompass.Api.Models;

namespace AICompass.Api.Services.RefreshTokens;

public sealed class RefreshTokenService(
    IRefreshTokenStore store,
    IRefreshTokenCodec codec,
    TimeProvider timeProvider) : IRefreshTokenService
{
    private const int FamilyLifetimeDays = 90;
    private const int SlidingLifetimeDays = 30;
    private const string ReuseRevocationReason = "RefreshTokenReuse";

    public async Task<RefreshTokenOperationResult> CreateFamilyAsync(
        string userId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        var now = UtcNow();
        var familyExpiresAt = now.AddDays(FamilyLifetimeDays);
        var generated = codec.Generate();
        var token = new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            TokenHash = generated.TokenHash,
            FamilyId = Guid.NewGuid(),
            CreatedAt = now,
            FamilyExpiresAt = familyExpiresAt,
            ExpiresAt = Min(now.AddDays(SlidingLifetimeDays), familyExpiresAt),
        };

        await store.AddAsync(token, cancellationToken);
        return RefreshTokenOperationResult.Success(generated.RawToken, token.FamilyId, token.ExpiresAt, token.UserId);
    }

    public async Task<RefreshTokenOperationResult> RotateAsync(
        string? presentedToken,
        CancellationToken cancellationToken = default)
    {
        if (!codec.TryHashToken(presentedToken, out var tokenHash))
        {
            return RefreshTokenOperationResult.Invalid();
        }

        var predecessor = await store.FindByTokenHashAsync(tokenHash, cancellationToken);
        if (predecessor is null)
        {
            return RefreshTokenOperationResult.Invalid();
        }

        var now = UtcNow();
        if (predecessor.ConsumedAt is not null)
        {
            await RevokeForReuseAsync(predecessor, now, cancellationToken);
            return RefreshTokenOperationResult.Reuse();
        }

        if (predecessor.RevokedAt is not null ||
            predecessor.ExpiresAt <= now ||
            predecessor.FamilyExpiresAt <= now)
        {
            return RefreshTokenOperationResult.Invalid();
        }

        if (!await store.IsFamilyConsistentAsync(
                predecessor.UserId,
                predecessor.FamilyId,
                predecessor.FamilyExpiresAt,
                cancellationToken))
        {
            return RefreshTokenOperationResult.Invalid();
        }

        var generated = codec.Generate();
        var successor = new RefreshToken
        {
            Id = Guid.NewGuid(),
            UserId = predecessor.UserId,
            TokenHash = generated.TokenHash,
            FamilyId = predecessor.FamilyId,
            CreatedAt = now,
            FamilyExpiresAt = predecessor.FamilyExpiresAt,
            ExpiresAt = Min(now.AddDays(SlidingLifetimeDays), predecessor.FamilyExpiresAt),
        };

        var writeStatus = await store.TryConsumeAndAddSuccessorAsync(
            predecessor.Id,
            predecessor.RowVersion,
            successor,
            now,
            cancellationToken);

        if (writeStatus == RefreshTokenRotationWriteStatus.Rotated)
        {
            return RefreshTokenOperationResult.Success(
                generated.RawToken,
                successor.FamilyId,
                successor.ExpiresAt,
                successor.UserId);
        }

        return await ResolveConcurrencyConflictAsync(tokenHash, now, cancellationToken);
    }

    public async Task<bool> RevokeFamilyAsync(
        string userId,
        Guid familyId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        ValidateRevocationArguments(userId, reason);

        var rowsAffected = await store.RevokeActiveFamilyAsync(
            userId,
            familyId,
            UtcNow(),
            reason,
            cancellationToken);
        return rowsAffected > 0;
    }

    public Task<int> RevokeAllForUserAsync(
        string userId,
        string reason,
        CancellationToken cancellationToken = default)
    {
        ValidateRevocationArguments(userId, reason);

        return store.RevokeAllForUserAsync(
            userId,
            UtcNow(),
            reason,
            cancellationToken);
    }

    private static void ValidateRevocationArguments(string userId, string reason)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(userId);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(reason.Length, 64);
    }

    public async Task LogoutAsync(string? presentedToken, CancellationToken cancellationToken = default)
    {
        if (!codec.TryHashToken(presentedToken, out var tokenHash))
        {
            return;
        }

        var token = await store.FindByTokenHashAsync(tokenHash, cancellationToken);
        if (token is null || token.RevokedAt is not null)
        {
            return;
        }

        await store.RevokeActiveFamilyAsync(
            token.UserId,
            token.FamilyId,
            UtcNow(),
            "Logout",
            cancellationToken);
    }

    private async Task<RefreshTokenOperationResult> ResolveConcurrencyConflictAsync(
        byte[] tokenHash,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var current = await store.FindByTokenHashAsync(tokenHash, cancellationToken);
        if (current is null)
        {
            return RefreshTokenOperationResult.Invalid();
        }

        if (current.ConsumedAt is not null)
        {
            await RevokeForReuseAsync(current, now, cancellationToken);
            return RefreshTokenOperationResult.Reuse();
        }

        if (current.RevokedAt is not null || current.ExpiresAt <= now || current.FamilyExpiresAt <= now)
        {
            return RefreshTokenOperationResult.Invalid();
        }

        if (!await store.IsFamilyConsistentAsync(
                current.UserId,
                current.FamilyId,
                current.FamilyExpiresAt,
                cancellationToken))
        {
            return RefreshTokenOperationResult.Invalid();
        }

        return RefreshTokenOperationResult.Conflict();
    }

    private Task<int> RevokeForReuseAsync(
        RefreshToken consumedToken,
        DateTimeOffset now,
        CancellationToken cancellationToken) =>
        store.RevokeActiveFamilyAsync(
            consumedToken.UserId,
            consumedToken.FamilyId,
            now,
            ReuseRevocationReason,
            cancellationToken);

    private DateTimeOffset UtcNow() => timeProvider.GetUtcNow().ToUniversalTime();

    private static DateTimeOffset Min(DateTimeOffset left, DateTimeOffset right) => left <= right ? left : right;
}
