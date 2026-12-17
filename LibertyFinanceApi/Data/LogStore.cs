using Dapper;

namespace LibertyFinanceApi.Data;

/// <summary>Writes the Logs table. Texts longer than their column are cut, never refused.</summary>
public sealed class LogStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
{
    public async Task AddAsync(LogEntry entry)
    {
        var parameters = new DynamicParameters(entry);
        parameters.Add("Now", clock.GetUtcNow().UtcDateTime);
        await using var connection = connectionFactory.Create();
        await connection.ExecuteAsync(
            """
            INSERT INTO dbo.Logs (CreatedAt, IsMachine, StatusCode, Method, Path, UserId, Message, StackTrace)
            VALUES (@Now, @IsMachine, @StatusCode, LEFT(@Method, 10), LEFT(@Path, 400), @UserId, LEFT(@Message, 4000), @StackTrace)
            """,
            parameters);
    }
}
