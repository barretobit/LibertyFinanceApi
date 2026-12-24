using LibertyFinanceApi.Auth;
using LibertyFinanceApi.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;

namespace LibertyFinanceApi.Setup;

/// <summary>Who may call the API, from which websites, and how often (see RateLimits).</summary>
public static class SecuritySetup
{
    public const string AllowedOriginsSetting = "Cors:AllowedOrigins";

    public static string[] AllowedOrigins(this IConfiguration configuration) =>
        configuration.GetSection(AllowedOriginsSetting).Get<string[]>() ?? [];

    public static IServiceCollection AddSecurity(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
        services.AddScoped<PasswordService>();

        // Requests sign in with a session key in the Authorization header (no cookies).
        services
            .AddAuthentication(SessionAuthenticationHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>(SessionAuthenticationHandler.SchemeName, null);

        // Closed unless it says otherwise: only an endpoint marked [AllowAnonymous] is public.
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        // Only the listed websites may call the API from a browser. It asks for permission before each
        // call (a preflight), and remembers the answer per address for this long (Chrome: 2 hours at most).
        services.AddCors(options => options.AddDefaultPolicy(policy => policy
            .WithOrigins(configuration.AllowedOrigins())
            .WithMethods("GET", "POST", "PUT", "DELETE")
            .WithHeaders("Content-Type", "Authorization")
            .WithExposedHeaders("Retry-After")
            .SetPreflightMaxAge(TimeSpan.FromHours(2))));

        return services.AddRateLimits();
    }

    /// <summary>
    /// On every answer: browsers keep no copy of anybody's finances, take JSON for nothing else, and
    /// never show an answer as a page. Set at the last moment, as an error clears earlier headers.
    /// </summary>
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) => app.Use((context, next) =>
    {
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers.CacheControl = "no-store";
            headers.XContentTypeOptions = "nosniff";
            headers.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";
            return Task.CompletedTask;
        });
        return next(context);
    });
}
