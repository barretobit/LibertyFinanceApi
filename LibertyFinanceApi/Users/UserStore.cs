using Dapper;
using LibertyFinanceApi.Database;
using Microsoft.Data.SqlClient;

namespace LibertyFinanceApi.Users;

/// <summary>Thrown when a new user's email or username is already registered.</summary>
public sealed class DuplicateUserException(string message) : Exception(message);

/// <summary>
/// Reads and writes the Users table with plain SQL through Dapper.
/// Every value goes in as an @parameter: never build SQL text from input.
/// </summary>
public sealed class UserStore(DatabaseConnectionFactory connectionFactory)
{
    // SQL Server error numbers for a unique constraint or unique index violation.
    private const int UniqueConstraintViolation = 2627;
    private const int UniqueIndexViolation = 2601;

    public async Task<User?> FindByIdAsync(int id)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<User>(
            """
            SELECT Id, Name, Email, Username, PasswordHash, CreatedAt, LastLoginAt, FailedLoginCount, LockedUntil
            FROM dbo.Users
            WHERE Id = @Id
            """,
            new { Id = id });
    }

    public async Task<User?> FindByEmailAsync(string email)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<User>(
            """
            SELECT Id, Name, Email, Username, PasswordHash, CreatedAt, LastLoginAt, FailedLoginCount, LockedUntil
            FROM dbo.Users
            WHERE Email = @Email
            """,
            new { Email = email });
    }

    public async Task<User?> FindByUsernameAsync(string username)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<User>(
            """
            SELECT Id, Name, Email, Username, PasswordHash, CreatedAt, LastLoginAt, FailedLoginCount, LockedUntil
            FROM dbo.Users
            WHERE Username = @Username
            """,
            new { Username = username });
    }

    /// <summary>
    /// Inserts a user. The unique constraints decide duplicates, so two sign-ups
    /// racing for the same email or username cannot both succeed.
    /// </summary>
    public async Task<User> CreateAsync(string name, string email, string username, string passwordHash)
    {
        await using var connection = connectionFactory.Create();
        try
        {
            return await connection.QuerySingleAsync<User>(
                """
                INSERT INTO dbo.Users (Name, Email, Username, PasswordHash)
                OUTPUT INSERTED.Id, INSERTED.Name, INSERTED.Email, INSERTED.Username, INSERTED.PasswordHash,
                       INSERTED.CreatedAt, INSERTED.LastLoginAt, INSERTED.FailedLoginCount, INSERTED.LockedUntil
                VALUES (@Name, @Email, @Username, @PasswordHash)
                """,
                new { Name = name, Email = email, Username = username, PasswordHash = passwordHash });
        }
        catch (SqlException exception) when (exception.Number is UniqueConstraintViolation or UniqueIndexViolation)
        {
            if (exception.Message.Contains("UQ_Users_Email", StringComparison.Ordinal))
                throw new DuplicateUserException("This email is already registered.");
            if (exception.Message.Contains("UQ_Users_Username", StringComparison.Ordinal))
                throw new DuplicateUserException("This username is already taken.");
            throw;
        }
    }

    public async Task RecordSuccessfulLoginAsync(int id)
    {
        await using var connection = connectionFactory.Create();
        await connection.ExecuteAsync(
            """
            UPDATE dbo.Users
            SET LastLoginAt = SYSUTCDATETIME(), FailedLoginCount = 0, LockedUntil = NULL
            WHERE Id = @Id
            """,
            new { Id = id });
    }

    /// <summary>
    /// Counts a failed login. The failure that reaches <paramref name="maximumFailedLogins"/>
    /// locks the account until <paramref name="lockedUntil"/> and starts the count again.
    /// One statement, so parallel failures cannot lose a count.
    /// </summary>
    public async Task RecordFailedLoginAsync(int id, int maximumFailedLogins, DateTime lockedUntil)
    {
        await using var connection = connectionFactory.Create();
        await connection.ExecuteAsync(
            """
            UPDATE dbo.Users
            SET FailedLoginCount = CASE WHEN FailedLoginCount + 1 >= @MaximumFailedLogins THEN 0 ELSE FailedLoginCount + 1 END,
                LockedUntil      = CASE WHEN FailedLoginCount + 1 >= @MaximumFailedLogins THEN @LockedUntil ELSE LockedUntil END
            WHERE Id = @Id
            """,
            new { Id = id, MaximumFailedLogins = maximumFailedLogins, LockedUntil = lockedUntil });
    }

    public async Task UpdatePasswordHashAsync(int id, string passwordHash)
    {
        await using var connection = connectionFactory.Create();
        await connection.ExecuteAsync(
            "UPDATE dbo.Users SET PasswordHash = @PasswordHash WHERE Id = @Id",
            new { Id = id, PasswordHash = passwordHash });
    }
}
