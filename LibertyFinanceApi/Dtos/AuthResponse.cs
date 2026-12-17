namespace LibertyFinanceApi.Dtos;

/// <summary>Answer to register and login: the new session key and the signed-in user.</summary>
public sealed record AuthResponse(string Token, UserResponse User);
