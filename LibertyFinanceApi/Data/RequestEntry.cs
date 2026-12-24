namespace LibertyFinanceApi.Data;

/// <summary>Where a client is, as far as its network tells. Organization: its internet provider, or the company whose server it is.</summary>
public sealed record Location(string? Country, string? Region, string? City, string? Organization);

/// <summary>One row of the Requests table. Texts must already fit their column.</summary>
public sealed record RequestEntry
{
    // The sizes of the columns in sql/009-requests.sql.
    public const int OriginLength = 200, MethodLength = 10, PathLength = 400, UserAgentLength = 400;

    public required DateTime CreatedAt { get; init; }
    public required string Source { get; init; }
    public required string? Origin { get; init; }
    public required string Method { get; init; }
    public required string Path { get; init; }
    public required int StatusCode { get; init; }
    public required int DurationMs { get; init; }
    public required int? UserId { get; init; }
    public required string ClientAddress { get; init; }
    public required string? UserAgent { get; init; }
    public Location? Location { get; init; }
}
