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
/// /auth: register, login, logout and me, and what a user changes about their own account:
/// details, password, the sessions on other devices, and deleting it with all its data. Register and login return a session key, which the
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
            return TooManyFailures();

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

    /// <summary>Changes name, email and username.</summary>
    [Authorize]
    [HttpPut("me")]
    [EnableRateLimiting(RateLimitPolicy)]
    public async Task<IActionResult> ChangeDetails(ChangeUserRequest request)
    {
        var name = request.Name?.Trim() ?? "";
        var email = request.Email?.Trim().ToLowerInvariant() ?? "";
        var username = request.Username?.Trim().ToLowerInvariant() ?? "";
        var errors = RegistrationValidator.ValidateDetails(name, email, username);
        if (errors.Count > 0) return ValidationProblem(new ValidationProblemDetails(errors));

        var (user, refusal) = await FindUserWithPasswordAsync(request.CurrentPassword);
        if (user is null) return refusal!;

        try
        {
            await userStore.UpdateDetailsAsync(user.Id, name, email, username);
        }
        catch (DuplicateUserException exception)
        {
            return Conflict(new ErrorResponse(exception.Message));
        }

        return Ok(new UserResponse(user.Id, name, email, username));
    }

    /// <summary>Changes the password and ends the sessions on every other device.</summary>
    [Authorize]
    [HttpPut("password")]
    [EnableRateLimiting(RateLimitPolicy)]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request)
    {
        var newPassword = request.NewPassword ?? "";
        if (!RegistrationValidator.IsPassword(newPassword)) return Invalid("newPassword", RegistrationValidator.PasswordMessage);

        var (user, refusal) = await FindUserWithPasswordAsync(request.CurrentPassword);
        if (user is null) return refusal!;

        await userStore.UpdatePasswordHashAsync(user.Id, passwordHasher.HashPassword(user, newPassword));
        return Ok(new EndedSessionsResponse(await sessionStore.DeleteOthersAsync(user.Id, SessionId())));
    }

    /// <summary>Ends the sessions on every other device.</summary>
    [Authorize]
    [HttpDelete("sessions")]
    public async Task<IActionResult> EndOtherSessions() =>
        Ok(new EndedSessionsResponse(await sessionStore.DeleteOthersAsync(User.UserId(), SessionId())));

    /// <summary>Deletes the signed-in user with every profile and everything in them. It cannot be undone.</summary>
    [Authorize]
    [HttpDelete("me")]
    [EnableRateLimiting(RateLimitPolicy)]
    public async Task<IActionResult> Delete([FromBody] DeleteUserRequest request)
    {
        var (user, refusal) = await FindUserWithPasswordAsync(request.CurrentPassword);
        if (user is null) return refusal!;

        await userStore.DeleteAsync(user.Id);
        return NoContent();
    }

    // The signed-in user when the password is theirs, else why not. A wrong one counts as a failed
    // login, so a session left open somewhere is no way to guess the password. It is answered 400,
    // not 401: the session itself is fine.
    private async Task<(User? User, IActionResult? Refusal)> FindUserWithPasswordAsync(string? password)
    {
        var user = await userStore.FindByIdAsync(User.UserId());
        if (user is null) return (null, Unauthorized());

        var now = clock.GetUtcNow().UtcDateTime;
        if (user.LockedUntil > now) return (null, TooManyFailures());

        if (string.IsNullOrEmpty(password)) return (null, Invalid("currentPassword", "Enter your current password."));
        var isRight = password.Length <= RegistrationValidator.MaximumPasswordLength
            && passwordHasher.VerifyHashedPassword(user, user.PasswordHash, password) != PasswordVerificationResult.Failed;
        if (isRight) return (user, null);

        await userStore.RecordFailedLoginAsync(user.Id, MaximumFailedLogins, now + LockoutDuration);
        return (null, Invalid("currentPassword", "This is not your current password."));
    }

    private int SessionId() => int.Parse(User.FindFirstValue(SessionAuthenticationHandler.SessionIdClaim)!);

    private IActionResult Invalid(string field, string message) =>
        ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]> { [field] = [message] }));

    private ObjectResult TooManyFailures() => StatusCode(
        StatusCodes.Status429TooManyRequests,
        new ErrorResponse("Too many failed logins. Try again in " + (int)LockoutDuration.TotalMinutes + " minutes."));

    private UnauthorizedObjectResult InvalidLogin() => Unauthorized(new ErrorResponse(InvalidLoginMessage));
}
