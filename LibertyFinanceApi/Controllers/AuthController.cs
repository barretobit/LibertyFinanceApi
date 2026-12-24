using LibertyFinanceApi.Auth;
using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using LibertyFinanceApi.Setup;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LibertyFinanceApi.Controllers;

/// <summary>
/// /auth: register, login and logout. Register and login return a session key, which the website
/// sends back in the Authorization header (see SessionStore). What signed-in users do with their
/// own account is in UserController.
/// </summary>
[ApiController]
[AllowAnonymous]
[Route("auth")]
public sealed class AuthController(UserStore userStore, SessionStore sessionStore, PasswordService passwords) : ControllerBase
{
    [HttpPost("register")]
    [EnableRateLimiting(RateLimits.RegistrationPolicy)]
    public async Task<IActionResult> Register(RegisterRequest request)
    {
        var details = UserDetails.From(request.Name, request.Email, request.Username);
        var password = request.Password ?? "";
        var errors = RegistrationValidator.Validate(details, password);
        if (errors.Count > 0) return ValidationProblem(new ValidationProblemDetails(errors));

        User user;
        try
        {
            user = await userStore.CreateAsync(details, passwords.Hash(password));
        }
        catch (DuplicateUserException exception)
        {
            return Conflict(new ErrorResponse(exception.Message));
        }

        var sessionKey = await sessionStore.CreateAsync(user.Id);
        return Created("/auth/me", new AuthResponse(sessionKey, UserResponse.From(user)));
    }

    [HttpPost("login")]
    [EnableRateLimiting(RateLimits.PasswordPolicy)]
    public async Task<IActionResult> Login(LoginRequest request)
    {
        var login = request.Login?.Trim().ToLowerInvariant() ?? "";
        var password = request.Password ?? "";
        if (login.Length == 0 || password.Length is 0 or > RegistrationValidator.MaximumPasswordLength)
            return InvalidLogin();

        var user = await userStore.FindByLoginAsync(login);
        var check = await passwords.CheckAsync(user, password);
        if (check is PasswordCheck.Locked) return this.TooManyFailedLogins();
        if (user is null || check is PasswordCheck.Wrong) return InvalidLogin();

        await userStore.RecordSuccessfulLoginAsync(user.Id);
        var sessionKey = await sessionStore.CreateAsync(user.Id);
        return Ok(new AuthResponse(sessionKey, UserResponse.From(user)));
    }

    // Ends the session whose key came with the request. Without a valid key there is
    // nothing to end, and the answer is the same.
    [HttpPost("logout")]
    public async Task<IActionResult> Logout()
    {
        if (User.FindSessionId() is { } sessionId) await sessionStore.DeleteAsync(sessionId);
        return NoContent();
    }

    // The same answer for an unknown login and a wrong password,
    // so it does not reveal which emails and usernames exist.
    private UnauthorizedObjectResult InvalidLogin() => Unauthorized(new ErrorResponse("Invalid login or password."));
}
