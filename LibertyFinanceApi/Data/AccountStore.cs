using Dapper;
using LibertyFinanceApi.Dtos;

namespace LibertyFinanceApi.Data;

/// <summary>An account worth what it holds at the market price.</summary>
public sealed record MarketAccount(string Type, string Currency)
{
    /// <summary>It holds stocks and funds, each with its symbol; the others hold metal.</summary>
    public bool HoldsShares => Type == "Investment Account";
}

/// <summary>Accounts table. Portfolio and custodian must be of the same profile. Deleting an account deletes its goal allocations.</summary>
public sealed class AccountStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
    : ProfileItemStore<AccountDto>(connectionFactory, clock, Sql)
{
    public static readonly ProfileItemSql Sql = new(
        Table: "dbo.Accounts",
        InProfile: $"PortfolioId IN ({ProfileIds.Portfolios})",
        Insert:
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
        WHERE @PortfolioId IN ({ProfileIds.Portfolios})
          AND (@CustodianId IS NULL OR @CustodianId IN ({ProfileIds.Custodians}))
        """,
        Update:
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
        WHERE Id = @Id AND PortfolioId IN ({ProfileIds.Portfolios})
          AND @PortfolioId IN ({ProfileIds.Portfolios})
          AND (@CustodianId IS NULL OR @CustodianId IN ({ProfileIds.Custodians}))
        """);

    /// <summary>Whether the account ever held anything: it is then closed (DisabledOn), never deleted.</summary>
    public Task<bool> HasHistoryAsync(int profileId, int id) => AnyAsync(
        $"""
        SELECT 1 FROM dbo.Accounts a
        WHERE a.Id = @Id AND a.PortfolioId IN ({ProfileIds.Portfolios})
          AND (a.OpeningValue > 0 OR a.OpeningQuantity > 0
               OR EXISTS (SELECT 1 FROM dbo.Transactions t WHERE t.AccountId = a.Id)
               OR EXISTS (SELECT 1 FROM dbo.Assets s WHERE s.AccountId = a.Id))
        """,
        profileId, id);

    /// <summary>The account when its value comes from the market (AutomaticValues), else null.</summary>
    public async Task<MarketAccount?> FindMarketAccountAsync(int profileId, int id)
    {
        await using var connection = ConnectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<MarketAccount>(
            $"SELECT Type, Currency FROM dbo.Accounts WHERE Id = @Id AND AutomaticValues = 1 AND PortfolioId IN ({ProfileIds.Portfolios})",
            new { ProfileId = profileId, Id = id });
    }
}
