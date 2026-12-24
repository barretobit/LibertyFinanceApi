using LibertyFinanceApi.Dtos;

namespace LibertyFinanceApi.Data;

/// <summary>Portfolios table: groups of accounts.</summary>
public sealed class PortfolioStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
    : ProfileItemStore<PortfolioDto>(connectionFactory, clock, Sql)
{
    public static readonly ProfileItemSql Sql = new(
        Table: "dbo.Portfolios",
        InProfile: "ProfileId = @ProfileId",
        Insert:
        """
        INSERT INTO dbo.Portfolios (ProfileId, Name, Description, CreatedAt, UpdatedAt)
        OUTPUT INSERTED.*
        VALUES (@ProfileId, @Name, @Description, @Now, @Now)
        """,
        Update:
        """
        UPDATE dbo.Portfolios
        SET Name = @Name, Description = @Description, UpdatedAt = @Now
        OUTPUT INSERTED.*
        WHERE Id = @Id AND ProfileId = @ProfileId
        """);

    /// <summary>Whether the portfolio has accounts, closed ones too: it is then not deleted.</summary>
    public Task<bool> HasAccountsAsync(int profileId, int id) => AnyAsync(
        $"SELECT 1 FROM dbo.Accounts WHERE PortfolioId = @Id AND PortfolioId IN ({ProfileIds.Portfolios})",
        profileId, id);
}
