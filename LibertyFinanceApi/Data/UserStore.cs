using Dapper;
using Microsoft.Data.SqlClient;

namespace LibertyFinanceApi.Data;

/// <summary>
/// Reads and writes the Users table with plain SQL through Dapper.
/// Every value goes in as an @parameter: never build SQL text from input.
/// </summary>
public sealed class UserStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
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
                INSERT INTO dbo.Users (Name, Email, Username, PasswordHash, CreatedAt, UpdatedAt)
                OUTPUT INSERTED.Id, INSERTED.Name, INSERTED.Email, INSERTED.Username, INSERTED.PasswordHash,
                       INSERTED.CreatedAt, INSERTED.LastLoginAt, INSERTED.FailedLoginCount, INSERTED.LockedUntil
                VALUES (@Name, @Email, @Username, @PasswordHash, @Now, @Now)
                """,
                new { Name = name, Email = email, Username = username, PasswordHash = passwordHash, Now = clock.GetUtcNow().UtcDateTime });
        }
        catch (SqlException exception) when (exception.Number is UniqueConstraintViolation or UniqueIndexViolation)
        {
            if (DuplicateUser(exception) is { } duplicate) throw duplicate;
            throw;
        }
    }

    public async Task RecordSuccessfulLoginAsync(int id)
    {
        await using var connection = connectionFactory.Create();
        await connection.ExecuteAsync(
            """
            UPDATE dbo.Users
            SET LastLoginAt = @Now, FailedLoginCount = 0, LockedUntil = NULL
            WHERE Id = @Id
            """,
            new { Id = id, Now = clock.GetUtcNow().UtcDateTime });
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

    /// <summary>Sets name, email and username. The unique constraints decide duplicates, as in CreateAsync.</summary>
    public async Task UpdateDetailsAsync(int id, string name, string email, string username)
    {
        await using var connection = connectionFactory.Create();
        try
        {
            await connection.ExecuteAsync(
                "UPDATE dbo.Users SET Name = @Name, Email = @Email, Username = @Username, UpdatedAt = @Now WHERE Id = @Id",
                new { Id = id, Name = name, Email = email, Username = username, Now = clock.GetUtcNow().UtcDateTime });
        }
        catch (SqlException exception) when (exception.Number is UniqueConstraintViolation or UniqueIndexViolation)
        {
            if (DuplicateUser(exception) is { } duplicate) throw duplicate;
            throw;
        }
    }

    /// <summary>
    /// Deletes the user with everything of theirs: sessions, profiles and all in them go with the
    /// Users row (ON DELETE CASCADE), the logs by their UserId. All or nothing, and for good.
    /// </summary>
    public async Task DeleteAsync(int id)
    {
        await using var connection = connectionFactory.Create();
        await connection.ExecuteAsync(
            """
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            DELETE FROM dbo.Logs WHERE UserId = @Id;
            DELETE FROM dbo.Users WHERE Id = @Id;
            COMMIT TRANSACTION;
            """,
            new { Id = id });
    }

    private static DuplicateUserException? DuplicateUser(SqlException exception)
    {
        if (exception.Message.Contains("UQ_Users_Email", StringComparison.Ordinal))
            return new DuplicateUserException("This email is already registered.");
        if (exception.Message.Contains("UQ_Users_Username", StringComparison.Ordinal))
            return new DuplicateUserException("This username is already taken.");
        return null;
    }

    /// <summary>The user's preferences as a JSON object, or null when none were saved.</summary>
    public async Task<string?> FindPreferencesAsync(int id)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<string?>(
            "SELECT Preferences FROM dbo.Users WHERE Id = @Id",
            new { Id = id });
    }

    public async Task UpdatePreferencesAsync(int id, string preferences)
    {
        await using var connection = connectionFactory.Create();
        await connection.ExecuteAsync(
            "UPDATE dbo.Users SET Preferences = @Preferences, UpdatedAt = @Now WHERE Id = @Id",
            new { Id = id, Preferences = preferences, Now = clock.GetUtcNow().UtcDateTime });
    }
}
