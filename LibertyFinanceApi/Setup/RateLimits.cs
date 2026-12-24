using System.Globalization;
using System.Threading.RateLimiting;
using LibertyFinanceApi.Dtos;
using LibertyFinanceApi.Monitoring;
using Microsoft.AspNetCore.RateLimiting;

namespace LibertyFinanceApi.Setup;

/// <summary>
/// How many requests one client may send. The settings are in appsettings.json, under RateLimiting.
/// Every request counts for RequestsPerMinute, and one that can write also for WritesPerMinute.
/// A refused request (429) reaches neither the database nor the Logs table.
/// </summary>
public static class RateLimits
{
    /// <summary>For endpoints that check a password.</summary>
    public const string PasswordPolicy = "password";

    /// <summary>For the one endpoint that lets a stranger add rows: signing up.</summary>
    public const string RegistrationPolicy = "registration";

    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1), Hour = TimeSpan.FromHours(1);

    public static IServiceCollection AddRateLimits(this IServiceCollection services) => services.AddRateLimiter(options =>
    {
        options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
        options.OnRejected = AnswerRefusedAsync;
        options.GlobalLimiter = PartitionedRateLimiter.CreateChained(
            PartitionedRateLimiter.Create<HttpContext, string>(context => PerClient(context, "RequestsPerMinute", 300, Minute)),
            PartitionedRateLimiter.Create<HttpContext, string>(context => OnlyReads(context.Request)
                ? RateLimitPartition.GetNoLimiter("reads")
                : PerClient(context, "WritesPerMinute", 120, Minute)));
        options.AddPolicy(PasswordPolicy, context => PerClient(context, "AuthRequestsPerMinute", 10, Minute));
        options.AddPolicy(RegistrationPolicy, context => PerClient(context, "RegistrationsPerHour", 20, Hour));
    });

    private static bool OnlyReads(HttpRequest request) =>
        HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method);

    private static RateLimitPartition<string> PerClient(HttpContext context, string setting, int defaultLimit, TimeSpan window)
    {
        var limit = context.RequestServices.GetRequiredService<IConfiguration>().GetValue("RateLimiting:" + setting, defaultLimit);
        return RateLimitPartition.GetFixedWindowLimiter(ClientAddress.RateLimitKey(context), _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = limit,
            Window = window,
            QueueLimit = 0,
        });
    }

    /// <summary>Also for the limits other projects add: the reason, and when to try again.</summary>
    private static async ValueTask AnswerRefusedAsync(OnRejectedContext context, CancellationToken cancellation)
    {
        var message = "Too many requests. Try again later.";
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait))
        {
            var seconds = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds));
            context.HttpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
            message = "Too many requests. Try again in " + (seconds <= 90 ? seconds + " seconds." : Math.Ceiling(seconds / 60m) + " minutes.");
        }
        await context.HttpContext.Response.WriteAsJsonAsync(new ErrorResponse(message), cancellation);
    }
}
