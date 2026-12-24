using LibertyFinanceApi.Auth;
using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using LibertyFinanceApi.Setup;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace LibertyFinanceApi.Controllers;

/// <summary>
/// /auth/me, /auth/password and /auth/sessions: what signed-in users see and change of their own
/// account: details, password, the sessions on other devices, and deleting it with all its data.
/// </summary>
[ApiController]
[Authorize]
[Route("auth")]
public sealed class UserController(UserStore userStore, SessionStore sessionStore, PasswordService passwords) : ControllerBase
{
    [HttpGet("me")]
    public async Task<IActionResult> Me()
    {
        var user = await userStore.FindByIdAsync(User.UserId());
        return user is null ? Unauthorized() : Ok(UserResponse.From(user));
    }

    /// <summary>Changes name, email and username.</summary>
    [HttpPut("me")]
    [EnableRateLimiting(RateLimits.PasswordPolicy)]
    public async Task<IActionResult> ChangeDetails(ChangeUserRequest request)
    {
        var details = UserDetails.From(request.Name, request.Email, request.Username);
        var errors = RegistrationValidator.ValidateDetails(details);
        if (errors.Count > 0) return ValidationProblem(new ValidationProblemDetails(errors));
        if (await RefuseWrongPasswordAsync(request.CurrentPassword) is { } refusal) return refusal;

        try
        {
            await userStore.UpdateDetailsAsync(User.UserId(), details);
        }
        catch (DuplicateUserException exception)
        {
            return Conflict(new ErrorResponse(exception.Message));
        }

        return Ok(new UserResponse(User.UserId(), details.Name, details.Email, details.Username));
    }

    /// <summary>Changes the password and ends the sessions on every other device.</summary>
    [HttpPut("password")]
    [EnableRateLimiting(RateLimits.PasswordPolicy)]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request)
    {
        var newPassword = request.NewPassword ?? "";
        if (!RegistrationValidator.IsPassword(newPassword)) return Invalid("newPassword", RegistrationValidator.PasswordMessage);
        if (await RefuseWrongPasswordAsync(request.CurrentPassword) is { } refusal) return refusal;

        await userStore.UpdatePasswordHashAsync(User.UserId(), passwords.Hash(newPassword));
        return await EndOtherSessions();
    }

    /// <summary>Ends the sessions on every other device.</summary>
    [HttpDelete("sessions")]
    public async Task<IActionResult> EndOtherSessions() =>
        Ok(new EndedSessionsResponse(await sessionStore.DeleteOthersAsync(User.UserId(), User.FindSessionId()!.Value)));

    /// <summary>Deletes the signed-in user with every profile and everything in them. It cannot be undone.</summary>
    [HttpDelete("me")]
    [EnableRateLimiting(RateLimits.PasswordPolicy)]
    public async Task<IActionResult> Delete([FromBody] DeleteUserRequest request)
    {
        if (await RefuseWrongPasswordAsync(request.CurrentPassword) is { } refusal) return refusal;

        await userStore.DeleteAsync(User.UserId());
        return NoContent();
    }

    /// <summary>
    /// Null when it is the signed-in user's password, else the answer that says why not. A wrong one is
    /// answered 400, not 401: the session itself is fine.
    /// </summary>
    private async Task<IActionResult?> RefuseWrongPasswordAsync(string? password)
    {
        var user = await userStore.FindByIdAsync(User.UserId());
        if (user is null) return Unauthorized();
        if (string.IsNullOrEmpty(password)) return Invalid("currentPassword", "Enter your current password.");

        return await passwords.CheckAsync(user, password) switch
        {
            PasswordCheck.Right => null,
            PasswordCheck.Locked => this.TooManyFailedLogins(),
            _ => Invalid("currentPassword", "This is not your current password."),
        };
    }

    private ActionResult Invalid(string field, string message) =>
        ValidationProblem(new ValidationProblemDetails(new Dictionary<string, string[]> { [field] = [message] }));
}
