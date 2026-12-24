using LibertyFinanceApi.Dtos;

namespace LibertyFinanceApi.Data;

/// <summary>Custodians table: banks, brokers and other institutions that hold accounts.</summary>
public sealed class CustodianStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
    : ProfileItemStore<CustodianDto>(connectionFactory, clock, Sql)
{
    public static readonly ProfileItemSql Sql = new(
        Table: "dbo.Custodians",
        InProfile: "ProfileId = @ProfileId",
        Insert:
        """
        INSERT INTO dbo.Custodians (ProfileId, Name, Notes, CreatedAt, UpdatedAt)
        OUTPUT INSERTED.*
        VALUES (@ProfileId, @Name, @Notes, @Now, @Now)
        """,
        Update:
        """
        UPDATE dbo.Custodians
        SET Name = @Name, Notes = @Notes, UpdatedAt = @Now
        OUTPUT INSERTED.*
        WHERE Id = @Id AND ProfileId = @ProfileId
        """)
    {
        // Removes the custodian from its accounts first: the accounts stay.
        Delete =
            $"""
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            UPDATE dbo.Accounts SET CustodianId = NULL, UpdatedAt = @Now
            WHERE CustodianId = @Id AND PortfolioId IN ({ProfileIds.Portfolios});
            DELETE FROM dbo.Custodians WHERE Id = @Id AND ProfileId = @ProfileId;
            COMMIT;
            """,
    };
}
