using System.Security.Cryptography;
using Microsoft.AspNetCore.WebUtilities;

namespace AICompass.Api.Services.RefreshTokens;

/// <summary>
/// Encodes exactly 32 CSPRNG bytes as unpadded Base64URL and hashes those decoded bytes with SHA-256.
/// </summary>
public sealed class RefreshTokenCodec : IRefreshTokenCodec
{
    public const int TokenMaterialLengthBytes = 32;
    public const int TokenHashLengthBytes = 32;

    public GeneratedRefreshToken Generate()
    {
        var tokenMaterial = RandomNumberGenerator.GetBytes(TokenMaterialLengthBytes);
        var rawToken = WebEncoders.Base64UrlEncode(tokenMaterial);
        var tokenHash = SHA256.HashData(tokenMaterial);
        CryptographicOperations.ZeroMemory(tokenMaterial);
        return new GeneratedRefreshToken(rawToken, tokenHash);
    }

    public bool TryHashToken(string? token, out byte[] tokenHash)
    {
        tokenHash = [];
        if (string.IsNullOrEmpty(token))
        {
            return false;
        }

        byte[] tokenMaterial;
        try
        {
            tokenMaterial = WebEncoders.Base64UrlDecode(token);
        }
        catch (FormatException)
        {
            return false;
        }
        catch (ArgumentException)
        {
            return false;
        }

        if (tokenMaterial.Length != TokenMaterialLengthBytes ||
            !string.Equals(WebEncoders.Base64UrlEncode(tokenMaterial), token, StringComparison.Ordinal))
        {
            CryptographicOperations.ZeroMemory(tokenMaterial);
            return false;
        }

        tokenHash = SHA256.HashData(tokenMaterial);
        CryptographicOperations.ZeroMemory(tokenMaterial);
        return true;
    }
}
