using Dapper;
using LibertyFinanceApi.Dtos;

namespace LibertyFinanceApi.Data;

/// <summary>Assets table: items of Tangible Asset and Real Estate accounts. The account must be of the same profile.</summary>
public sealed class AssetStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
{
    /// <summary>The list of profile @ProfileId. Also part of ProfileDataStore's batch.</summary>
    public const string ListSql = $"SELECT * FROM dbo.Assets WHERE AccountId IN ({ProfileSql.AccountIds}) ORDER BY Id";

    public async Task<IEnumerable<AssetDto>> ListAsync(int profileId)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QueryAsync<AssetDto>(
            ListSql,
            new { ProfileId = profileId });
    }

    /// <summary>Null when the account is not in the profile.</summary>
    public async Task<AssetDto?> CreateAsync(int profileId, AssetDto asset)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<AssetDto>(
            $"""
            INSERT INTO dbo.Assets (AccountId, Name, Currency, PurchaseDate, PurchaseValue, MortgageAtPurchase,
                DepreciationPercent, OwnershipPercent, SaleDate, SaleValue, CreatedAt, UpdatedAt)
            OUTPUT INSERTED.*
            SELECT @AccountId, @Name, @Currency, @PurchaseDate, @PurchaseValue, @MortgageAtPurchase,
                @DepreciationPercent, @OwnershipPercent, @SaleDate, @SaleValue, @Now, @Now
            WHERE @AccountId IN ({ProfileSql.AccountIds})
            """,
            ProfileSql.Parameters(asset, profileId, clock));
    }

    /// <summary>Null when the asset, or the account it points to, is not in the profile.</summary>
    public async Task<AssetDto?> UpdateAsync(int profileId, int id, AssetDto asset)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<AssetDto>(
            $"""
            UPDATE dbo.Assets
            SET AccountId = @AccountId, Name = @Name, Currency = @Currency, PurchaseDate = @PurchaseDate,
                PurchaseValue = @PurchaseValue, MortgageAtPurchase = @MortgageAtPurchase,
                DepreciationPercent = @DepreciationPercent, OwnershipPercent = @OwnershipPercent,
                SaleDate = @SaleDate, SaleValue = @SaleValue, UpdatedAt = @Now
            OUTPUT INSERTED.*
            WHERE Id = @Id AND AccountId IN ({ProfileSql.AccountIds}) AND @AccountId IN ({ProfileSql.AccountIds})
            """,
            ProfileSql.Parameters(asset with { Id = id }, profileId, clock));
    }

    /// <summary>Deletes the asset with its history. False when it is not in the profile.</summary>
    public async Task<bool> DeleteAsync(int profileId, int id)
    {
        await using var connection = connectionFactory.Create();
        var deleted = await connection.ExecuteAsync(
            $"DELETE FROM dbo.Assets WHERE Id = @Id AND AccountId IN ({ProfileSql.AccountIds})",
            new { Id = id, ProfileId = profileId });
        return deleted > 0;
    }
}
