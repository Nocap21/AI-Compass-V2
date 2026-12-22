namespace AICompass.Api.Contracts;

public sealed record CurrentUserResponse(string UserId, string Email, IReadOnlyList<string> Roles);
