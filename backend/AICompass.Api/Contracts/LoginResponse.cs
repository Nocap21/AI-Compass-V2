namespace AICompass.Api.Contracts;

public sealed record LoginResponse(string AccessToken, int ExpiresIn, LoginUserResponse User);

public sealed record LoginUserResponse(string Id, string FullName, string Email, IReadOnlyList<string> Roles);
