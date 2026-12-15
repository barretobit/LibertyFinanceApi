using LibertyFinanceApi.Users;

namespace LibertyFinanceApi.Auth;

public sealed record RegisterRequest(string? Name, string? Email, string? Username, string? Password);

/// <summary><c>Login</c> is an email (contains "@") or a username.</summary>
public sealed record LoginRequest(string? Login, string? Password);

/// <summary>What the API returns about a user. Never includes the password hash.</summary>
public sealed record UserResponse(int Id, string Name, string Email, string Username)
{
    public static UserResponse From(User user) => new(user.Id, user.Name, user.Email, user.Username);
}

/// <summary>Answer to register and login: the new session key and the signed-in user.</summary>
public sealed record AuthResponse(string Token, UserResponse User);

public sealed record ErrorResponse(string Error);
