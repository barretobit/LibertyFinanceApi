using LibertyFinanceApi.Data;
using LibertyFinanceApi.Filters;
using Microsoft.AspNetCore.Mvc;

namespace LibertyFinanceApi.Setup;

/// <summary>How the controllers read requests and write answers.</summary>
public static class ControllerSetup
{
    /// <summary>The largest thing the website sends is a few kilobytes. The server's own limit would be 30 MB.</summary>
    private const int MaximumBodyBytes = 256 * 1024;

    public static IServiceCollection AddApiControllers(this IServiceCollection services)
    {
        // A request body must have every `required` field, and null only where the type allows it,
        // or the answer is 400. MVC's own implicit [Required] is off: it would refuse empty notes.
        services
            .AddControllers(options =>
            {
                options.Filters.Add(new RequestSizeLimitAttribute(MaximumBodyBytes));
                options.Filters.Add<DatabaseRuleExceptionFilter>();
                options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
            })
            .AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.RespectNullableAnnotations = true;
                options.JsonSerializerOptions.Converters.Add(new UtcDateTimeConverter());
            });
        return services;
    }
}
