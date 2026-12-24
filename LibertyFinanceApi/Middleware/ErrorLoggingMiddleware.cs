using System.Data.Common;
using System.Text;
using LibertyFinanceApi.Auth;
using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using Microsoft.AspNetCore.WebUtilities;

namespace LibertyFinanceApi.Middleware;

/// <summary>
/// Logs answers of 400 or more in the Logs table. A 4xx is a user's wrong action, logged with the
/// answer the API sent. An unhandled exception is answered 500 and logged as a system error with its
/// stack trace. Request bodies, query strings and headers are never logged: they can hold passwords
/// and session keys. A failure to log never changes the answer.
/// Not logged here, only in the Requests table: too many requests (429) and addresses that do not
/// exist. Strangers cause them without end, and each would cost a write.
/// </summary>
public sealed class ErrorLoggingMiddleware(RequestDelegate next, ILogger<ErrorLoggingMiddleware> logger)
{
    /// <summary>An answer can repeat what the user sent: this much tells what was wrong.</summary>
    private const int MaximumAnswerLength = 1_000;

    public async Task InvokeAsync(HttpContext context, LogStore logStore)
    {
        // The answer is kept in memory first, so an error can still replace it, and a 4xx can be logged.
        var responseBody = context.Response.Body;
        using var bufferedBody = new MemoryStream();
        context.Response.Body = bufferedBody;
        Exception? crash;
        try
        {
            crash = await RunAsync(context);
        }
        finally
        {
            context.Response.Body = responseBody;
        }

        bufferedBody.Position = 0;
        await bufferedBody.CopyToAsync(responseBody);

        if (IsWorthLogging(context))
            await WriteLogAsync(logStore, EntryFor(context, crash, Encoding.UTF8.GetString(bufferedBody.ToArray())));
    }

    /// <summary>Runs the request. Returns the exception when it crashed, which is then answered 500.</summary>
    private async Task<Exception?> RunAsync(HttpContext context)
    {
        try
        {
            await next(context);
            return null;
        }
        catch (Exception exception) when (context.RequestAborted.IsCancellationRequested && exception is OperationCanceledException or DbException)
        {
            // The browser left before the answer was ready, which stopped the work: no error.
            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
            return null;
        }
        catch (BadHttpRequestException exception) when (!context.Response.HasStarted)
        {
            // The server could not read the request: its body is too large, or broke off.
            await AnswerAsync(context, exception.StatusCode, ReasonPhrases.GetReasonPhrase(exception.StatusCode) + ".");
            return null;
        }
        catch (Exception exception) when (!context.Response.HasStarted)
        {
            logger.LogError(exception, "Unhandled exception on {Method} {Path}", context.Request.Method, context.Request.Path);
            await AnswerAsync(context, StatusCodes.Status500InternalServerError, "Unexpected error.");
            return exception;
        }
    }

    private static async Task AnswerAsync(HttpContext context, int statusCode, string message)
    {
        context.Response.Clear();
        context.Response.StatusCode = statusCode;
        await context.Response.WriteAsJsonAsync(new ErrorResponse(message));
    }

    private static bool IsWorthLogging(HttpContext context) =>
        context.Response.StatusCode >= 400
        && context.Response.StatusCode is not (StatusCodes.Status429TooManyRequests or StatusCodes.Status499ClientClosedRequest)
        && context.GetEndpoint() is not null;

    private static LogEntry EntryFor(HttpContext context, Exception? crash, string answer)
    {
        var statusCode = context.Response.StatusCode;
        var message = crash is not null ? crash.GetType().Name + ": " + crash.Message
            : answer.Length > MaximumAnswerLength ? answer[..MaximumAnswerLength]
            : answer.Length > 0 ? answer
            : ReasonPhrases.GetReasonPhrase(statusCode);
        return new LogEntry(
            IsMachine: statusCode >= 500,
            StatusCode: statusCode,
            Method: context.Request.Method,
            Path: context.Request.Path,
            UserId: context.User.FindUserId(),
            Message: message,
            StackTrace: crash?.ToString());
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
