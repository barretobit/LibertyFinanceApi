using System.Security.Claims;
using System.Text.Encodings.Web;
using LibertyFinanceApi.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace LibertyFinanceApi.Auth;

/// <summary>
/// Signs a request in from its "Authorization: Bearer &lt;session key&gt;" header.
/// A header, not a cookie: browsers send it to the API from any site (GitHub Pages
/// included), where they would block a cookie from another site.
/// </summary>
public sealed class SessionAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    SessionStore sessionStore)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "SessionKey";
    public const string SessionIdClaim = "session_id";

    private const string BearerPrefix = "Bearer ";
    // A key is 43 characters; anything far longer is not one, and is not looked up.
    private const int MaximumKeyLength = 100;

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        string? header = Request.Headers.Authorization;
        if (string.IsNullOrEmpty(header) || !header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
            return AuthenticateResult.NoResult();

        var key = header[BearerPrefix.Length..].Trim();
        if (key.Length == 0 || key.Length > MaximumKeyLength)
            return AuthenticateResult.Fail("Invalid session key.");

        var session = await sessionStore.FindActiveAsync(key);
        if (session is null)
            return AuthenticateResult.Fail("Unknown or expired session key.");

        var identity = new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, session.UserId.ToString()),
                new Claim(SessionIdClaim, session.Id.ToString()),
            ],
            SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = "Bearer";
        return Task.CompletedTask;
    }
}
