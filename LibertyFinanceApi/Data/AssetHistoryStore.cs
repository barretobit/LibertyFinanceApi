using Dapper;
using LibertyFinanceApi.Dtos;

namespace LibertyFinanceApi.Data;

/// <summary>AssetHistory table: dated values and mortgages of assets. The asset must be of the same profile.</summary>
public sealed class AssetHistoryStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
{
    /// <summary>The list of profile @ProfileId. Also part of ProfileDataStore's batch.</summary>
    public const string ListSql = $"SELECT * FROM dbo.AssetHistory WHERE AssetId IN ({ProfileSql.AssetIds}) ORDER BY Id";

    public async Task<IEnumerable<AssetHistoryDto>> ListAsync(int profileId)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QueryAsync<AssetHistoryDto>(
            ListSql,
            new { ProfileId = profileId });
    }

    /// <summary>Null when the asset is not in the profile.</summary>
    public async Task<AssetHistoryDto?> CreateAsync(int profileId, AssetHistoryDto entry)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<AssetHistoryDto>(
            $"""
            INSERT INTO dbo.AssetHistory (AssetId, Kind, Date, Amount, CreatedAt, UpdatedAt)
            OUTPUT INSERTED.*
            SELECT @AssetId, @Kind, @Date, @Amount, @Now, @Now
            WHERE @AssetId IN ({ProfileSql.AssetIds})
            """,
            ProfileSql.Parameters(entry, profileId, clock));
    }

    /// <summary>Null when the entry, or the asset it points to, is not in the profile.</summary>
    public async Task<AssetHistoryDto?> UpdateAsync(int profileId, int id, AssetHistoryDto entry)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<AssetHistoryDto>(
            $"""
            UPDATE dbo.AssetHistory
            SET AssetId = @AssetId, Kind = @Kind, Date = @Date, Amount = @Amount, UpdatedAt = @Now
            OUTPUT INSERTED.*
            WHERE Id = @Id AND AssetId IN ({ProfileSql.AssetIds}) AND @AssetId IN ({ProfileSql.AssetIds})
            """,
            ProfileSql.Parameters(entry with { Id = id }, profileId, clock));
    }

    /// <summary>False when it is not in the profile.</summary>
    public async Task<bool> DeleteAsync(int profileId, int id)
    {
        await using var connection = connectionFactory.Create();
        var deleted = await connection.ExecuteAsync(
            $"DELETE FROM dbo.AssetHistory WHERE Id = @Id AND AssetId IN ({ProfileSql.AssetIds})",
            new { Id = id, ProfileId = profileId });
        return deleted > 0;
    }
}
