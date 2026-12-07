namespace MiniVault.Protocol.Contracts;

public sealed record RegisterRequest(string Username, string Password);

public sealed record LoginRequest(string Username, string Password);

public sealed record UserInfoResponse(Guid Id, string Username, bool IsAdmin);

public sealed record AuthResponse(
    string AccessToken,
    string TokenType,
    DateTimeOffset ExpiresAt,
    UserInfoResponse User);
