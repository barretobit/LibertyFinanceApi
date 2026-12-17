using System.Security.Claims;
using LibertyFinanceApi.Auth;
using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LibertyFinanceApi.Controllers;

/// <summary>
/// /auth: register, login, logout and me. Register and login return a session key, which the
/// website sends back in the Authorization header (see SessionStore). Passwords are hashed
/// (PBKDF2 with a random salt per user), never stored or logged as text.
/// </summary>
[ApiController]
[Route("auth")]
public sealed class AuthController(
    UserStore userStore, SessionStore sessionStore, IPasswordHasher<User> passwordHasher, TimeProvider clock) : ControllerBase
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

    [HttpPost("register")]
    [EnableRateLimiting(RateLimitPolicy)]
    public async Task<IActionResult> Register(RegisterRequest request)
    {
        var name = request.Name?.Trim() ?? "";
        var email = request.Email?.Trim().ToLowerInvariant() ?? "";
        var username = request.Username?.Trim().ToLowerInvariant() ?? "";
        var password = request.Password ?? "";

        var errors = RegistrationValidator.Validate(name, email, username, password);
        if (errors.Count > 0) return ValidationProblem(new ValidationProblemDetails(errors));

        var passwordHash = passwordHasher.HashPassword(new User(), password);
        User user;
        try
        {
            user = await userStore.CreateAsync(name, email, username, passwordHash);
        }
        catch (DuplicateUserException exception)
        {
            return Conflict(new ErrorResponse(exception.Message));
        }

        var sessionKey = await sessionStore.CreateAsync(user.Id);
        return Created("/auth/me", new AuthResponse(sessionKey, UserResponse.From(user)));
    }

    [HttpPost("login")]
    [EnableRateLimiting(RateLimitPolicy)]
    public async Task<IActionResult> Login(LoginRequest request)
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

        var now = clock.GetUtcNow().UtcDateTime;
        if (user.LockedUntil > now)
            return StatusCode(
                StatusCodes.Status429TooManyRequests,
                new ErrorResponse("Too many failed logins. Try again in " + (int)LockoutDuration.TotalMinutes + " minutes."));

        var verification = passwordHasher.VerifyHashedPassword(user, user.PasswordHash, password);
        if (verification == PasswordVerificationResult.Failed)
        {
            await userStore.RecordFailedLoginAsync(user.Id, MaximumFailedLogins, now + LockoutDuration);
            return InvalidLogin();
        }

        // The hasher asks for a new hash when its settings got stronger since this one was made.
        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
            await userStore.UpdatePasswordHashAsync(user.Id, passwordHasher.HashPassword(user, password));

        await userStore.RecordSuccessfulLoginAsync(user.Id);
        var sessionKey = await sessionStore.CreateAsync(user.Id);
        return Ok(new AuthResponse(sessionKey, UserResponse.From(user)));
    }

    // Ends the session whose key came with the request. Without a valid key there is
    // nothing to end, and the answer is the same.
    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        if (int.TryParse(User.FindFirstValue(SessionAuthenticationHandler.SessionIdClaim), out var sessionId))
            await sessionStore.DeleteAsync(sessionId);
        return NoContent();
    }

    [Authorize]
    [HttpGet("me")]
    public async Task<IActionResult> Me()
    {
        var user = await userStore.FindByIdAsync(User.UserId());
        return user is null ? Unauthorized() : Ok(UserResponse.From(user));
    }

    private UnauthorizedObjectResult InvalidLogin() => Unauthorized(new ErrorResponse(InvalidLoginMessage));
}
