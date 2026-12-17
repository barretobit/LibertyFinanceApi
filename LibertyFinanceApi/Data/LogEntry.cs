namespace LibertyFinanceApi.Data;

/// <summary>
/// One row of the Logs table. IsMachine: true for a system error (a bug), false for a user's
/// wrong action. StatusCode, Method and Path are null for an error logged outside a request.
/// </summary>
public sealed record LogEntry(
    bool IsMachine,
    int? StatusCode,
    string? Method,
    string? Path,
    int? UserId,
    string Message,
    string? StackTrace);
