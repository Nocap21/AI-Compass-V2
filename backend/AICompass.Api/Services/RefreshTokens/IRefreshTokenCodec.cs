using System.Text.Json.Serialization;

namespace AICompass.Api.Services.RefreshTokens;

public interface IRefreshTokenCodec
{
    GeneratedRefreshToken Generate();

    bool TryHashToken(string? token, out byte[] tokenHash);
}

public sealed class GeneratedRefreshToken
{
    private readonly byte[] tokenHash;

    internal GeneratedRefreshToken(string rawToken, byte[] tokenHash)
    {
        RawToken = rawToken;
        this.tokenHash = tokenHash.ToArray();
    }

    [JsonIgnore]
    public string RawToken { get; }

    [JsonIgnore]
    public byte[] TokenHash => tokenHash.ToArray();

    public override string ToString() => "[redacted refresh token]";
}
