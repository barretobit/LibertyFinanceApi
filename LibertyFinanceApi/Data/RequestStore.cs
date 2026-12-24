using Dapper;

namespace LibertyFinanceApi.Data;

/// <summary>Writes the Requests table: who used the API, and from where.</summary>
public sealed class RequestStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
{
    /// <summary>A day with more requests than this is a flood: the rest of the day is not written, so it cannot fill the database.</summary>
    public const int MaximumPerDay = 10_000;

    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(90);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task AddAsync(IReadOnlyCollection<RequestEntry> entries)
    {
        await using var connection = connectionFactory.Create();
        await connection.OpenAsync();
        var writtenToday = await connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM dbo.Requests WHERE CreatedAt >= @Today", new { Today = Now.Date });

        // A user deleted since then leaves no id behind.
        await using var transaction = await connection.BeginTransactionAsync();
        await connection.ExecuteAsync(
            """
            INSERT INTO dbo.Requests (CreatedAt, Source, Origin, Method, Path, StatusCode, DurationMs, UserId,
                ClientAddress, Country, Region, City, Organization, UserAgent)
            VALUES (@CreatedAt, @Source, @Origin, @Method, @Path, @StatusCode, @DurationMs, (SELECT Id FROM dbo.Users WHERE Id = @UserId),
                @ClientAddress, LEFT(@Country, 100), LEFT(@Region, 100), LEFT(@City, 100), LEFT(@Organization, 200), @UserAgent)
            """,
            entries.Take(Math.Max(0, MaximumPerDay - writtenToday)).Select(entry => new
            {
                entry.CreatedAt,
                entry.Source,
                entry.Origin,
                entry.Method,
                entry.Path,
                entry.StatusCode,
                entry.DurationMs,
                entry.UserId,
                entry.ClientAddress,
                entry.Location?.Country,
                entry.Location?.Region,
                entry.Location?.City,
                entry.Location?.Organization,
                entry.UserAgent,
            }),
            transaction);
        await transaction.CommitAsync();
    }

    public async Task DeleteOldAsync()
    {
        await using var connection = connectionFactory.Create();
        await connection.ExecuteAsync("DELETE FROM dbo.Requests WHERE CreatedAt < @Before", new { Before = Now - KeptFor });
    }
}
