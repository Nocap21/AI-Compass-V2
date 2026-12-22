using System.Text.Json.Serialization;

namespace AICompass.Api.Services.RefreshTokens;

public enum RefreshTokenOperationStatus
{
    Succeeded,
    InvalidToken,
    ReuseDetected,
    ConcurrencyConflict,
}

public sealed class RefreshTokenOperationResult
{
    private RefreshTokenOperationResult(
        RefreshTokenOperationStatus status,
        string? rawToken = null,
        Guid? familyId = null,
        DateTimeOffset? expiresAt = null,
        string? userId = null)
    {
        Status = status;
        RawToken = rawToken;
        FamilyId = familyId;
        ExpiresAt = expiresAt;
        UserId = userId;
    }

    public RefreshTokenOperationStatus Status { get; }

    /// <summary>Available only to trusted service callers; never place this value in a response body or log.</summary>
    [JsonIgnore]
    public string? RawToken { get; }

    public Guid? FamilyId { get; }

    public DateTimeOffset? ExpiresAt { get; }

    public string? UserId { get; }

    public static RefreshTokenOperationResult Success(
        string rawToken,
        Guid familyId,
        DateTimeOffset expiresAt,
        string? userId = null) =>
        new(RefreshTokenOperationStatus.Succeeded, rawToken, familyId, expiresAt, userId);

    public static RefreshTokenOperationResult Invalid() => new(RefreshTokenOperationStatus.InvalidToken);

    public static RefreshTokenOperationResult Reuse() => new(RefreshTokenOperationStatus.ReuseDetected);

    public static RefreshTokenOperationResult Conflict() => new(RefreshTokenOperationStatus.ConcurrencyConflict);

    public override string ToString() => $"RefreshTokenOperationResult({Status}, [token redacted])";
}
