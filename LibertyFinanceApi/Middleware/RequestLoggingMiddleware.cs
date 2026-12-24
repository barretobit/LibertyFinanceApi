using System.Diagnostics;
using LibertyFinanceApi.Auth;
using LibertyFinanceApi.Data;
using LibertyFinanceApi.Monitoring;
using LibertyFinanceApi.Setup;

namespace LibertyFinanceApi.Middleware;

/// <summary>
/// Notes every request for the Requests table: who called what, from where, how it ended and how long it
/// took. Query strings, bodies and session keys are never noted.
/// </summary>
public sealed class RequestLoggingMiddleware(RequestDelegate next, RequestLog log, IConfiguration configuration, TimeProvider clock)
{
    private readonly string[] allowedOrigins = configuration.AllowedOrigins();

    public async Task InvokeAsync(HttpContext context)
    {
        var startedAt = clock.GetUtcNow().UtcDateTime;
        var stopwatch = Stopwatch.StartNew();
        try
        {
            await next(context);
        }
        finally
        {
            var origin = context.Request.Headers.Origin.ToString();
            var source = RequestSource.Of(origin, allowedOrigins);
            // Our own website asking for permission before a call: the call itself comes right after.
            var isOwnPreflight = HttpMethods.IsOptions(context.Request.Method) && source == RequestSource.LibertyFinance;
            if (!isOwnPreflight)
            {
                log.Add(new RequestEntry
                {
                    CreatedAt = startedAt,
                    Source = source,
                    Origin = Cut(origin, RequestEntry.OriginLength),
                    Method = Cut(context.Request.Method, RequestEntry.MethodLength)!,
                    Path = Cut(context.Request.Path, RequestEntry.PathLength) ?? "/",
                    StatusCode = context.Response.StatusCode,
                    DurationMs = (int)stopwatch.ElapsedMilliseconds,
                    UserId = context.User.FindUserId(),
                    ClientAddress = ClientAddress.Of(context),
                    UserAgent = Cut(context.Request.Headers.UserAgent, RequestEntry.UserAgentLength),
                });
            }
        }
    }

    private static string? Cut(string? text, int length) =>
        string.IsNullOrEmpty(text) ? null : text.Length <= length ? text : text[..length];
}
