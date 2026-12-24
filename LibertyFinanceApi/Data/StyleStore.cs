using Dapper;

namespace LibertyFinanceApi.Data;

/// <summary>The Styles table: how each user likes Max, as one JSON object. The one for VAULTY is kept by its own project.</summary>
public sealed class StyleStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
{
    /// <summary>Null when the user never saved one.</summary>
    public async Task<string?> FindAsync(int userId)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<string?>(
            "SELECT Choices FROM dbo.Styles WHERE UserId = @UserId",
            new { UserId = userId });
    }

    /// <summary>Replaces the user's style. The lock lets two devices save their first one at the same time.</summary>
    public async Task SaveAsync(int userId, string choices)
    {
        await using var connection = connectionFactory.Create();
        await connection.ExecuteAsync(
            """
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            UPDATE dbo.Styles WITH (UPDLOCK, SERIALIZABLE) SET Choices = @Choices, UpdatedAt = @Now WHERE UserId = @UserId;
            IF @@ROWCOUNT = 0 INSERT INTO dbo.Styles (UserId, Choices, CreatedAt, UpdatedAt) VALUES (@UserId, @Choices, @Now, @Now);
            COMMIT TRANSACTION;
            """,
            new { UserId = userId, Choices = choices, Now = clock.GetUtcNow().UtcDateTime });
    }
}
