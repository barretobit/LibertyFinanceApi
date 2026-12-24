using LibertyFinanceApi.Dtos;

namespace LibertyFinanceApi.Data;

/// <summary>Expenses table.</summary>
public sealed class ExpenseStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
    : ProfileItemStore<ExpenseDto>(connectionFactory, clock, Sql)
{
    public static readonly ProfileItemSql Sql = new(
        Table: "dbo.Expenses",
        InProfile: "ProfileId = @ProfileId",
        Insert:
        """
        INSERT INTO dbo.Expenses (ProfileId, Year, Description, Amount, Currency, Frequency, PaymentMonth, Notes, CreatedAt, UpdatedAt)
        OUTPUT INSERTED.*
        VALUES (@ProfileId, @Year, @Description, @Amount, @Currency, @Frequency, @PaymentMonth, @Notes, @Now, @Now)
        """,
        Update:
        """
        UPDATE dbo.Expenses
        SET Year = @Year, Description = @Description, Amount = @Amount, Currency = @Currency,
            Frequency = @Frequency, PaymentMonth = @PaymentMonth, Notes = @Notes, UpdatedAt = @Now
        OUTPUT INSERTED.*
        WHERE Id = @Id AND ProfileId = @ProfileId
        """)
    {
        MaximumRows = 5_000,
    };
}
