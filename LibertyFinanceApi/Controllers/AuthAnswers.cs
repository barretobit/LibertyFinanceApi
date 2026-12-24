using LibertyFinanceApi.Auth;
using LibertyFinanceApi.Dtos;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceApi.Controllers;

/// <summary>An answer that AuthController and UserController share.</summary>
public static class AuthAnswers
{
    public static ObjectResult TooManyFailedLogins(this ControllerBase controller) => controller.StatusCode(
        StatusCodes.Status429TooManyRequests,
        new ErrorResponse("Too many failed logins. Try again in " + (int)PasswordService.LockoutDuration.TotalMinutes + " minutes."));
}
