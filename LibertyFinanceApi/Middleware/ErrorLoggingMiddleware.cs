using System.Text;
using LibertyFinanceApi.Auth;
using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using Microsoft.AspNetCore.WebUtilities;

namespace LibertyFinanceApi.Middleware;

/// <summary>
/// Logs every answer of 400 or more in the Logs table. A 4xx is a user's wrong action, logged
/// with the answer the API sent. An unhandled exception is answered 500 and logged as a system
/// error with its stack trace. Request bodies, query strings and headers are never logged:
/// they can hold passwords and session keys. A failure to log never changes the answer.
/// </summary>
public sealed class ErrorLoggingMiddleware(RequestDelegate next, ILogger<ErrorLoggingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context, LogStore logStore)
    {
        // The answer is kept in memory first, so an error can still replace it, and a 4xx can be logged.
        var responseBody = context.Response.Body;
        using var bufferedBody = new MemoryStream();
        context.Response.Body = bufferedBody;
        Exception? unhandledException = null;
        try
        {
            await next(context);
        }
        catch (Exception exception) when (!context.Response.HasStarted)
        {
            unhandledException = exception;
            logger.LogError(exception, "Unhandled exception on {Method} {Path}", context.Request.Method, context.Request.Path);
            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;
            await context.Response.WriteAsJsonAsync(new ErrorResponse("Unexpected error."));
        }
        finally
        {
            context.Response.Body = responseBody;
        }

        bufferedBody.Position = 0;
        await bufferedBody.CopyToAsync(responseBody);

        var statusCode = context.Response.StatusCode;
        if (statusCode < 400) return;

        var answer = Encoding.UTF8.GetString(bufferedBody.ToArray());
        await WriteLogAsync(logStore, new LogEntry(
            IsMachine: unhandledException is not null || statusCode >= 500,
            StatusCode: statusCode,
            Method: context.Request.Method,
            Path: context.Request.Path,
            UserId: context.User.Identity?.IsAuthenticated == true ? context.User.UserId() : null,
            Message: unhandledException is not null
                ? unhandledException.GetType().Name + ": " + unhandledException.Message
                : answer.Length > 0 ? answer : ReasonPhrases.GetReasonPhrase(statusCode),
            StackTrace: unhandledException?.ToString()));
    }

    private async Task WriteLogAsync(LogStore logStore, LogEntry entry)
    {
        try
        {
            await logStore.AddAsync(entry);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Could not write to the Logs table.");
        }
    }
}
