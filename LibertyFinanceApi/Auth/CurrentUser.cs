using System.Security.Claims;

namespace LibertyFinanceApi.Auth;

public static class CurrentUser
{
    /// <summary>The signed-in user's id. Only for endpoints that require authorization.</summary>
    public static int UserId(this ClaimsPrincipal principal) =>
        int.Parse(principal.FindFirstValue(ClaimTypes.NameIdentifier)!);
}
