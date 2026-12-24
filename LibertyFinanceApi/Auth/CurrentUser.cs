using System.Security.Claims;

namespace LibertyFinanceApi.Auth;

/// <summary>Who sent the request, from the claims of SessionAuthenticationHandler.</summary>
public static class CurrentUser
{
    /// <summary>The signed-in user's id. Only for endpoints that require authorization.</summary>
    public static int UserId(this ClaimsPrincipal principal) =>
        principal.FindUserId() ?? throw new InvalidOperationException("Nobody is signed in.");

    /// <summary>The signed-in user's id, or null when nobody is signed in.</summary>
    public static int? FindUserId(this ClaimsPrincipal principal) => principal.FindNumber(ClaimTypes.NameIdentifier);

    /// <summary>The id of the session the request came with, or null when nobody is signed in.</summary>
    public static int? FindSessionId(this ClaimsPrincipal principal) => principal.FindNumber(SessionAuthenticationHandler.SessionIdClaim);

    private static int? FindNumber(this ClaimsPrincipal principal, string claim) =>
        int.TryParse(principal.FindFirstValue(claim), out var number) ? number : null;
}
