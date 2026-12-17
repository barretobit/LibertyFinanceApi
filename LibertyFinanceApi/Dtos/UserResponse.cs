using LibertyFinanceApi.Data;

namespace LibertyFinanceApi.Dtos;

/// <summary>What the API returns about a user. Never includes the password hash.</summary>
public sealed record UserResponse(int Id, string Name, string Email, string Username)
{
    public static UserResponse From(User user) => new(user.Id, user.Name, user.Email, user.Username);
}
