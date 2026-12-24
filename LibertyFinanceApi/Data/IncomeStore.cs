using LibertyFinanceApi.Dtos;

namespace LibertyFinanceApi.Data;

/// <summary>Incomes table.</summary>
public sealed class IncomeStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
    : ProfileItemStore<IncomeDto>(connectionFactory, clock, Sql)
{
    public static readonly ProfileItemSql Sql = new(
        Table: "dbo.Incomes",
        InProfile: "ProfileId = @ProfileId",
        Insert:
        """
        INSERT INTO dbo.Incomes (ProfileId, Month, Date, Source, Amount, Currency, Notes, CreatedAt, UpdatedAt)
        OUTPUT INSERTED.*
        VALUES (@ProfileId, @Month, @Date, @Source, @Amount, @Currency, @Notes, @Now, @Now)
        """,
        Update:
        """
        UPDATE dbo.Incomes
        SET Month = @Month, Date = @Date, Source = @Source, Amount = @Amount, Currency = @Currency,
            Notes = @Notes, UpdatedAt = @Now
        OUTPUT INSERTED.*
        WHERE Id = @Id AND ProfileId = @ProfileId
        """)
    {
        MaximumRows = 5_000,
    };
}
