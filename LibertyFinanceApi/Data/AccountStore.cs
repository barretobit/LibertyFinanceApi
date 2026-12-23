using Dapper;
using LibertyFinanceApi.Dtos;

namespace LibertyFinanceApi.Data;

/// <summary>Accounts table. Portfolio and custodian must be of the same profile.</summary>
public sealed class AccountStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
{
    /// <summary>The list of profile @ProfileId. Also part of ProfileDataStore's batch.</summary>
    public const string ListSql = $"SELECT * FROM dbo.Accounts WHERE PortfolioId IN ({ProfileSql.PortfolioIds}) ORDER BY Id";

    public async Task<IEnumerable<AccountDto>> ListAsync(int profileId)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QueryAsync<AccountDto>(
            ListSql,
            new { ProfileId = profileId });
    }

    /// <summary>Null when the portfolio or custodian is not in the profile.</summary>
    public async Task<AccountDto?> CreateAsync(int profileId, AccountDto account)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<AccountDto>(
            $"""
            INSERT INTO dbo.Accounts (PortfolioId, CustodianId, Name, Type, Currency, MetalType,
                OpeningDate, OpeningValue, OpeningCostBasis, OpeningQuantity,
                TrackPerformance, ValueOnly, AutomaticValues, IncludeInNetWorth, IncludeInLiquidNetWorth, Notes, DisabledOn, CreatedAt, UpdatedAt)
            OUTPUT INSERTED.*
            SELECT @PortfolioId, @CustodianId, @Name, @Type, @Currency, @MetalType,
                @OpeningDate, @OpeningValue, @OpeningCostBasis, @OpeningQuantity,
                @TrackPerformance, @ValueOnly,
                CASE @Type WHEN 'Precious Metal' THEN 1 WHEN 'Investment Account' THEN ISNULL(@AutomaticValues, 0) ELSE 0 END,
                @IncludeInNetWorth, @IncludeInLiquidNetWorth, @Notes, @DisabledOn, @Now, @Now
            WHERE @PortfolioId IN ({ProfileSql.PortfolioIds})
              AND (@CustodianId IS NULL OR @CustodianId IN ({ProfileSql.CustodianIds}))
            """,
            ProfileSql.Parameters(account, profileId, clock));
    }

    /// <summary>Null when the account, or the portfolio or custodian it points to, is not in the profile.</summary>
    public async Task<AccountDto?> UpdateAsync(int profileId, int id, AccountDto account)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<AccountDto>(
            $"""
            UPDATE dbo.Accounts
            SET PortfolioId = @PortfolioId, CustodianId = @CustodianId, Name = @Name, Type = @Type, Currency = @Currency,
                MetalType = @MetalType, OpeningDate = @OpeningDate, OpeningValue = @OpeningValue,
                OpeningCostBasis = @OpeningCostBasis, OpeningQuantity = @OpeningQuantity,
                TrackPerformance = @TrackPerformance, ValueOnly = @ValueOnly,
                AutomaticValues = CASE @Type WHEN 'Precious Metal' THEN 1 WHEN 'Investment Account' THEN ISNULL(@AutomaticValues, AutomaticValues) ELSE 0 END,
                IncludeInNetWorth = @IncludeInNetWorth,
                IncludeInLiquidNetWorth = @IncludeInLiquidNetWorth, Notes = @Notes, DisabledOn = @DisabledOn, UpdatedAt = @Now
            OUTPUT INSERTED.*
            WHERE Id = @Id AND PortfolioId IN ({ProfileSql.PortfolioIds})
              AND @PortfolioId IN ({ProfileSql.PortfolioIds})
              AND (@CustodianId IS NULL OR @CustodianId IN ({ProfileSql.CustodianIds}))
            """,
            ProfileSql.Parameters(account with { Id = id }, profileId, clock));
    }

    /// <summary>Whether the account ever held anything: it is then closed (DisabledOn), never deleted.</summary>
    public async Task<bool> HasHistoryAsync(int profileId, int id)
    {
        await using var connection = connectionFactory.Create();
        return await connection.ExecuteScalarAsync<bool>(
            $"""
            SELECT CAST(COUNT(*) AS BIT) FROM dbo.Accounts a
            WHERE a.Id = @Id AND a.PortfolioId IN ({ProfileSql.PortfolioIds})
              AND (a.OpeningValue > 0 OR a.OpeningQuantity > 0
                   OR EXISTS (SELECT 1 FROM dbo.Transactions t WHERE t.AccountId = a.Id)
                   OR EXISTS (SELECT 1 FROM dbo.Assets s WHERE s.AccountId = a.Id))
            """,
            new { Id = id, ProfileId = profileId });
    }

    /// <summary>Whether the account's value comes from the market (AutomaticValues).</summary>
    public async Task<bool> HasAutomaticValuesAsync(int profileId, int id)
    {
        await using var connection = connectionFactory.Create();
        return await connection.ExecuteScalarAsync<bool>(
            $"SELECT CAST(COUNT(*) AS BIT) FROM dbo.Accounts WHERE Id = @Id AND AutomaticValues = 1 AND PortfolioId IN ({ProfileSql.PortfolioIds})",
            new { Id = id, ProfileId = profileId });
    }

    /// <summary>Deletes the account, with its goal allocations (one with history: see HasHistoryAsync). False when it is not in the profile.</summary>
    public async Task<bool> DeleteAsync(int profileId, int id)
    {
        await using var connection = connectionFactory.Create();
        var deleted = await connection.ExecuteAsync(
            $"DELETE FROM dbo.Accounts WHERE Id = @Id AND PortfolioId IN ({ProfileSql.PortfolioIds})",
            new { Id = id, ProfileId = profileId });
        return deleted > 0;
    }
}
