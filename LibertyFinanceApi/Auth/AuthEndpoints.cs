using System.Security.Claims;
using LibertyFinanceApi.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;

namespace LibertyFinanceApi.Auth;

/// <summary>
/// /auth endpoints: register, login, logout and me. The session is an HttpOnly cookie.
/// Passwords are hashed (PBKDF2 with a random salt per user), never stored or logged as text.
/// </summary>
public static class AuthEndpoints
{
    public const string RateLimitPolicy = "auth";

    private const int MaximumFailedLogins = 5;
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    // The same message for an unknown login and a wrong password,
    // so the answer does not reveal which emails and usernames exist.
    private const string InvalidLoginMessage = "Invalid login or password.";

    // Checking the password against this hash when no user matches keeps the
    // response time the same as for a real user with a wrong password.
    private static readonly string UnknownUserPasswordHash =
        new PasswordHasher<User>().HashPassword(new User(), Guid.NewGuid().ToString());

    public static void MapAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/auth");
        group.MapPost("/register", RegisterAsync).RequireRateLimiting(RateLimitPolicy);
        group.MapPost("/login", LoginAsync).RequireRateLimiting(RateLimitPolicy);
        // Cast to Delegate: a handler taking only HttpContext would otherwise be
        // treated as a RequestDelegate and its IResult would be discarded.
        group.MapPost("/logout", (Delegate)LogoutAsync);
        group.MapGet("/me", MeAsync).RequireAuthorization();
    }

    private static async Task<IResult> RegisterAsync(
        RegisterRequest request, UserStore userStore, IPasswordHasher<User> passwordHasher, HttpContext httpContext)
    {
        var name = request.Name?.Trim() ?? "";
        var email = request.Email?.Trim().ToLowerInvariant() ?? "";
        var username = request.Username?.Trim().ToLowerInvariant() ?? "";
        var password = request.Password ?? "";

        var errors = RegistrationValidator.Validate(name, email, username, password);
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var passwordHash = passwordHasher.HashPassword(new User(), password);
        User user;
        try
        {
            user = await userStore.CreateAsync(name, email, username, passwordHash);
        }
        catch (DuplicateUserException exception)
        {
            return Results.Conflict(new ErrorResponse(exception.Message));
        }

        await SignInAsync(httpContext, user);
        return Results.Created("/auth/me", UserResponse.From(user));
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request, UserStore userStore, IPasswordHasher<User> passwordHasher, HttpContext httpContext)
    {
        var login = request.Login?.Trim().ToLowerInvariant() ?? "";
        var password = request.Password ?? "";
        if (login.Length == 0 || password.Length == 0 || password.Length > RegistrationValidator.MaximumPasswordLength)
            return InvalidLogin();

        var user = login.Contains('@')
            ? await userStore.FindByEmailAsync(login)
            : await userStore.FindByUsernameAsync(login);

        if (user is null)
        {
            passwordHasher.VerifyHashedPassword(new User(), UnknownUserPasswordHash, password);
            return InvalidLogin();
        }

        if (user.LockedUntil > DateTime.UtcNow)
            return Results.Json(
                new ErrorResponse("Too many failed logins. Try again in " + (int)LockoutDuration.TotalMinutes + " minutes."),
                statusCode: StatusCodes.Status429TooManyRequests);

        var verification = passwordHasher.VerifyHashedPassword(user, user.PasswordHash, password);
        if (verification == PasswordVerificationResult.Failed)
        {
            await userStore.RecordFailedLoginAsync(user.Id, MaximumFailedLogins, DateTime.UtcNow + LockoutDuration);
            return InvalidLogin();
        }

        // The hasher asks for a new hash when its settings got stronger since this one was made.
        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
            await userStore.UpdatePasswordHashAsync(user.Id, passwordHasher.HashPassword(user, password));

        await userStore.RecordSuccessfulLoginAsync(user.Id);
        await SignInAsync(httpContext, user);
        return Results.Ok(UserResponse.From(user));
    }

    private static async Task<IResult> LogoutAsync(HttpContext httpContext)
    {
        await httpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return Results.NoContent();
    }

    private static async Task<IResult> MeAsync(UserStore userStore, HttpContext httpContext)
    {
        var userIdText = httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (!int.TryParse(userIdText, out var userId)) return Results.Unauthorized();

        // A session can outlive its user (deleted account): end it.
        var user = await userStore.FindByIdAsync(userId);
        if (user is null)
        {
            await httpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Unauthorized();
        }

        return Results.Ok(UserResponse.From(user));
    }

    private static IResult InvalidLogin() =>
        Results.Json(new ErrorResponse(InvalidLoginMessage), statusCode: StatusCodes.Status401Unauthorized);

    private static Task SignInAsync(HttpContext httpContext, User user)
    {
        var claims = new[]
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.Username),
        };
        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
        return httpContext.SignInAsync(
            CookieAuthenticationDefaults.AuthenticationScheme,
            principal,
            new AuthenticationProperties { IsPersistent = true });
    }
}
