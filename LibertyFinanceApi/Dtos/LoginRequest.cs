namespace LibertyFinanceApi.Dtos;

/// <summary><c>Login</c> is an email (contains "@") or a username.</summary>
public sealed record LoginRequest(string? Login, string? Password);
