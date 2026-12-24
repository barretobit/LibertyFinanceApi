using Dapper;

namespace LibertyFinanceApi.Data;

/// <summary>Writes the Logs table. Texts longer than their column are cut, never refused.</summary>
public sealed class LogStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
{
    /// <summary>For users' errors and for system errors, each on its own: a flood of wrong requests hides no crash and cannot fill the database.</summary>
    public const int MaximumPerDay = 1_000;

    public static readonly TimeSpan KeptFor = TimeSpan.FromDays(90);

    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task AddAsync(LogEntry entry)
    {
        var parameters = new DynamicParameters(entry);
        parameters.Add("Now", Now);
        parameters.Add("Today", Now.Date);
        parameters.Add("MaximumPerDay", MaximumPerDay);
        await using var connection = connectionFactory.Create();
        await connection.ExecuteAsync(
            """
            INSERT INTO dbo.Logs (CreatedAt, IsMachine, StatusCode, Method, Path, UserId, Message, StackTrace)
            SELECT @Now, @IsMachine, @StatusCode, LEFT(@Method, 10), LEFT(@Path, 400), @UserId, LEFT(@Message, 4000), @StackTrace
            WHERE (SELECT COUNT(*) FROM dbo.Logs WHERE IsMachine = @IsMachine AND CreatedAt >= @Today) < @MaximumPerDay
            """,
            parameters);
    }

    public async Task DeleteOldAsync()
    {
        await using var connection = connectionFactory.Create();
        await connection.ExecuteAsync("DELETE FROM dbo.Logs WHERE CreatedAt < @Before", new { Before = Now - KeptFor });
    }
}
