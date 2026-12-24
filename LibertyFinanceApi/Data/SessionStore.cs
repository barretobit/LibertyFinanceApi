using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Dapper;

namespace LibertyFinanceApi.Data;

/// <summary>
/// Session keys: a random 256-bit key per signed-in device, sent by the website in the
/// Authorization header. Only the key's SHA-256 hash is stored. A session lasts
/// <see cref="Lifetime"/> from its last use, and signing out deletes it at once.
/// </summary>
public sealed class SessionStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(30);

    // Using a session pushes its expiry back, at most once per hour, so most
    // requests only read the Sessions table.
    private static readonly TimeSpan RenewAfter = TimeSpan.FromHours(1);

    public static string NewKey() => Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));

    public static byte[] Hash(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));

    /// <summary>Starts a session for the user and returns its key. Also removes the user's expired sessions.</summary>
    public async Task<string> CreateAsync(int userId)
    {
        var key = NewKey();
        var now = clock.GetUtcNow().UtcDateTime;
        await using var connection = connectionFactory.Create();
        await connection.ExecuteAsync(
            """
            DELETE FROM dbo.Sessions WHERE UserId = @UserId AND ExpiresAt <= @Now;
            INSERT INTO dbo.Sessions (UserId, TokenHash, CreatedAt, LastUsedAt, ExpiresAt)
            VALUES (@UserId, @TokenHash, @Now, @Now, @ExpiresAt);
            """,
            new { UserId = userId, TokenHash = Hash(key), Now = now, ExpiresAt = now + Lifetime });
        return key;
    }

    /// <summary>The session for this key, or null when the key is unknown or expired.</summary>
    public async Task<ActiveSession?> FindActiveAsync(string key)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await using var connection = connectionFactory.Create();
        var session = await connection.QuerySingleOrDefaultAsync<ActiveSession>(
            """
            SELECT Id, UserId, LastUsedAt
            FROM dbo.Sessions
            WHERE TokenHash = @TokenHash AND ExpiresAt > @Now
            """,
            new { TokenHash = Hash(key), Now = now });

        if (session is not null && session.LastUsedAt < now - RenewAfter)
        {
            await connection.ExecuteAsync(
                "UPDATE dbo.Sessions SET LastUsedAt = @Now, ExpiresAt = @ExpiresAt WHERE Id = @Id",
                new { session.Id, Now = now, ExpiresAt = now + Lifetime });
        }

        return session;
    }

    /// <summary>Removes the sessions that expired, of every user.</summary>
    public async Task DeleteExpiredAsync()
    {
        await using var connection = connectionFactory.Create();
        await connection.ExecuteAsync("DELETE FROM dbo.Sessions WHERE ExpiresAt <= @Now", new { Now = clock.GetUtcNow().UtcDateTime });
    }

    public async Task DeleteAsync(int sessionId)
    {
        await using var connection = connectionFactory.Create();
        await connection.ExecuteAsync("DELETE FROM dbo.Sessions WHERE Id = @Id", new { Id = sessionId });
    }

    /// <summary>Ends every session of the user but this one. Returns how many still worked.</summary>
    public async Task<int> DeleteOthersAsync(int userId, int keptSessionId)
    {
        await using var connection = connectionFactory.Create();
        return await connection.ExecuteScalarAsync<int>(
            """
            SET NOCOUNT ON;
            DECLARE @Ended TABLE (ExpiresAt DATETIME2);
            DELETE FROM dbo.Sessions OUTPUT DELETED.ExpiresAt INTO @Ended WHERE UserId = @UserId AND Id <> @KeptSessionId;
            SELECT COUNT(*) FROM @Ended WHERE ExpiresAt > @Now;
            """,
            new { UserId = userId, KeptSessionId = keptSessionId, Now = clock.GetUtcNow().UtcDateTime });
    }
}
