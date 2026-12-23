using Dapper;
using LibertyFinanceApi.Dtos;

namespace LibertyFinanceApi.Data;

/// <summary>Portfolios table: groups of accounts.</summary>
public sealed class PortfolioStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
{
    /// <summary>The list of profile @ProfileId. Also part of ProfileDataStore's batch.</summary>
    public const string ListSql = "SELECT * FROM dbo.Portfolios WHERE ProfileId = @ProfileId ORDER BY Id";

    public async Task<IEnumerable<PortfolioDto>> ListAsync(int profileId)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QueryAsync<PortfolioDto>(
            ListSql,
            new { ProfileId = profileId });
    }

    /// <summary>The new portfolio.</summary>
    public async Task<PortfolioDto?> CreateAsync(int profileId, PortfolioDto portfolio)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<PortfolioDto>(
            """
            INSERT INTO dbo.Portfolios (ProfileId, Name, Description, CreatedAt, UpdatedAt)
            OUTPUT INSERTED.*
            VALUES (@ProfileId, @Name, @Description, @Now, @Now)
            """,
            ProfileSql.Parameters(portfolio, profileId, clock));
    }

    /// <summary>Null when it is not in the profile.</summary>
    public async Task<PortfolioDto?> UpdateAsync(int profileId, int id, PortfolioDto portfolio)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<PortfolioDto>(
            """
            UPDATE dbo.Portfolios
            SET Name = @Name, Description = @Description, UpdatedAt = @Now
            OUTPUT INSERTED.*
            WHERE Id = @Id AND ProfileId = @ProfileId
            """,
            ProfileSql.Parameters(portfolio with { Id = id }, profileId, clock));
    }

    /// <summary>Whether the portfolio has accounts, closed ones too: it is then not deleted.</summary>
    public async Task<bool> HasAccountsAsync(int profileId, int id)
    {
        await using var connection = connectionFactory.Create();
        return await connection.ExecuteScalarAsync<bool>(
            $"SELECT CAST(COUNT(*) AS BIT) FROM dbo.Accounts WHERE PortfolioId = @Id AND PortfolioId IN ({ProfileSql.PortfolioIds})",
            new { Id = id, ProfileId = profileId });
    }

    /// <summary>Deletes the portfolio (one with accounts: see HasAccountsAsync). False when it is not in the profile.</summary>
    public async Task<bool> DeleteAsync(int profileId, int id)
    {
        await using var connection = connectionFactory.Create();
        var deleted = await connection.ExecuteAsync(
            "DELETE FROM dbo.Portfolios WHERE Id = @Id AND ProfileId = @ProfileId",
            new { Id = id, ProfileId = profileId });
        return deleted > 0;
    }
}
