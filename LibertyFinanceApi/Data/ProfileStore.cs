using Dapper;
using LibertyFinanceApi.Dtos;

namespace LibertyFinanceApi.Data;

/// <summary>Profiles table. Every query keeps to the profiles of the given user.</summary>
public sealed class ProfileStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
{
    public async Task<bool> BelongsToUserAsync(int profileId, int userId)
    {
        await using var connection = connectionFactory.Create();
        var count = await connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM dbo.Profiles WHERE Id = @ProfileId AND UserId = @UserId",
            new { ProfileId = profileId, UserId = userId });
        return count == 1;
    }

    public async Task<IEnumerable<ProfileDto>> ListAsync(int userId)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QueryAsync<ProfileDto>(
            "SELECT * FROM dbo.Profiles WHERE UserId = @UserId ORDER BY Id",
            new { UserId = userId });
    }

    public async Task<ProfileDto> CreateAsync(int userId, ProfileDto profile)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleAsync<ProfileDto>(
            """
            INSERT INTO dbo.Profiles (UserId, Name, MainCurrency, CreatedAt, UpdatedAt)
            OUTPUT INSERTED.*
            VALUES (@UserId, @Name, @MainCurrency, @Now, @Now)
            """,
            new { UserId = userId, profile.Name, profile.MainCurrency, Now = clock.GetUtcNow().UtcDateTime });
    }

    /// <summary>Null when it is not a profile of the user.</summary>
    public async Task<ProfileDto?> UpdateAsync(int userId, int id, ProfileDto profile)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<ProfileDto>(
            """
            UPDATE dbo.Profiles
            SET Name = @Name, MainCurrency = @MainCurrency, UpdatedAt = @Now
            OUTPUT INSERTED.*
            WHERE Id = @Id AND UserId = @UserId
            """,
            new { Id = id, UserId = userId, profile.Name, profile.MainCurrency, Now = clock.GetUtcNow().UtcDateTime });
    }

    /// <summary>Deletes the profile with everything in it. False when it is not a profile of the user.</summary>
    public async Task<bool> DeleteAsync(int userId, int id)
    {
        await using var connection = connectionFactory.Create();
        var deleted = await connection.ExecuteAsync(
            "DELETE FROM dbo.Profiles WHERE Id = @Id AND UserId = @UserId",
            new { Id = id, UserId = userId });
        return deleted > 0;
    }
}
