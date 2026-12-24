namespace LibertyFinanceApi.Auth;

/// <summary>A user's name, email and username as they are stored: trimmed, and the last two in lower case.</summary>
public sealed record UserDetails(string Name, string Email, string Username)
{
    public static UserDetails From(string? name, string? email, string? username) => new(
        name?.Trim() ?? "",
        email?.Trim().ToLowerInvariant() ?? "",
        username?.Trim().ToLowerInvariant() ?? "");
}
