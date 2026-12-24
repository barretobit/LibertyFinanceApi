using LibertyFinanceApi.Dtos;

namespace LibertyFinanceApi.Data;

/// <summary>Debts table.</summary>
public sealed class DebtStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
    : ProfileItemStore<DebtDto>(connectionFactory, clock, Sql)
{
    public static readonly ProfileItemSql Sql = new(
        Table: "dbo.Debts",
        InProfile: "ProfileId = @ProfileId",
        Insert:
        """
        INSERT INTO dbo.Debts (ProfileId, Description, Person, Direction, Amount, Currency, Date, Notes, CreatedAt, UpdatedAt)
        OUTPUT INSERTED.*
        VALUES (@ProfileId, @Description, @Person, @Direction, @Amount, @Currency, @Date, @Notes, @Now, @Now)
        """,
        Update:
        """
        UPDATE dbo.Debts
        SET Description = @Description, Person = @Person, Direction = @Direction, Amount = @Amount,
            Currency = @Currency, Date = @Date, Notes = @Notes, UpdatedAt = @Now
        OUTPUT INSERTED.*
        WHERE Id = @Id AND ProfileId = @ProfileId
        """);
}
