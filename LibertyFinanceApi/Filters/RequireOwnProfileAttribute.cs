using LibertyFinanceApi.Auth;
using LibertyFinanceApi.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace LibertyFinanceApi.Filters;

/// <summary>
/// For controllers under /profiles/{profileId}: answers 404 unless the profile is one of the
/// signed-in user's. The stores then keep every query to that profile's rows.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class RequireOwnProfileAttribute : Attribute, IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var profileId = Convert.ToInt32(context.RouteData.Values["profileId"]);
        var profiles = context.HttpContext.RequestServices.GetRequiredService<ProfileStore>();
        if (await profiles.BelongsToUserAsync(profileId, context.HttpContext.User.UserId()))
            await next();
        else
            context.Result = new NotFoundResult();
    }
}
