using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Dapper;
using LibertyFinanceApi.Database;

namespace LibertyFinanceApi.Sessions;

/// <summary>A session that has not expired.</summary>
public sealed record ActiveSession(int Id, int UserId, DateTime LastUsedAt);

/// <summary>
/// Session keys: a random 256-bit key per signed-in device, sent by the website in the
/// Authorization header. Only the key's SHA-256 hash is stored. A session lasts
/// <see cref="Lifetime"/> from its last use, and signing out deletes it at once.
/// </summary>
public sealed class SessionStore(DatabaseConnectionFactory connectionFactory)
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
        await using var connection = connectionFactory.Create();
        await connection.ExecuteAsync(
            """
            DELETE FROM dbo.Sessions WHERE UserId = @UserId AND ExpiresAt <= SYSUTCDATETIME();
            INSERT INTO dbo.Sessions (UserId, TokenHash, ExpiresAt)
            VALUES (@UserId, @TokenHash, DATEADD(DAY, @LifetimeDays, SYSUTCDATETIME()));
            """,
            new { UserId = userId, TokenHash = Hash(key), LifetimeDays = (int)Lifetime.TotalDays });
        return key;
    }

    /// <summary>The session for this key, or null when the key is unknown or expired.</summary>
    public async Task<ActiveSession?> FindActiveAsync(string key)
    {
        await using var connection = connectionFactory.Create();
        var session = await connection.QuerySingleOrDefaultAsync<ActiveSession>(
            """
            SELECT Id, UserId, LastUsedAt
            FROM dbo.Sessions
            WHERE TokenHash = @TokenHash AND ExpiresAt > SYSUTCDATETIME()
            """,
            new { TokenHash = Hash(key) });

        if (session is not null && session.LastUsedAt < DateTime.UtcNow - RenewAfter)
        {
            await connection.ExecuteAsync(
                """
                UPDATE dbo.Sessions
                SET LastUsedAt = SYSUTCDATETIME(), ExpiresAt = DATEADD(DAY, @LifetimeDays, SYSUTCDATETIME())
                WHERE Id = @Id
                """,
                new { session.Id, LifetimeDays = (int)Lifetime.TotalDays });
        }

        return session;
    }

    public async Task DeleteAsync(int sessionId)
    {
        await using var connection = connectionFactory.Create();
        await connection.ExecuteAsync("DELETE FROM dbo.Sessions WHERE Id = @Id", new { Id = sessionId });
    }
}
