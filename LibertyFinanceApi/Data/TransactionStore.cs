using LibertyFinanceApi.Dtos;

namespace LibertyFinanceApi.Data;

/// <summary>Transactions table. The account must be of the same profile, and for a new transaction also active.</summary>
public sealed class TransactionStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
    : ProfileItemStore<TransactionDto>(connectionFactory, clock, Sql)
{
    public static readonly ProfileItemSql Sql = new(
        Table: "dbo.Transactions",
        InProfile: $"AccountId IN ({ProfileIds.Accounts})",
        Insert:
        $"""
        INSERT INTO dbo.Transactions (AccountId, Type, Date, Amount, Symbol, Quantity, UnitPrice, Fee, Notes, CreatedAt, UpdatedAt)
        OUTPUT INSERTED.*
        SELECT @AccountId, @Type, @Date, @Amount, @Symbol, @Quantity, @UnitPrice, @Fee, @Notes, @Now, @Now
        WHERE @AccountId IN ({ProfileIds.ActiveAccounts})
        """,
        Update:
        $"""
        UPDATE dbo.Transactions
        SET AccountId = @AccountId, Type = @Type, Date = @Date, Amount = @Amount, Symbol = @Symbol,
            Quantity = @Quantity, UnitPrice = @UnitPrice, Fee = @Fee, Notes = @Notes, UpdatedAt = @Now
        OUTPUT INSERTED.*
        WHERE Id = @Id AND AccountId IN ({ProfileIds.Accounts}) AND @AccountId IN ({ProfileIds.Accounts})
        """)
    {
        MaximumRows = 20_000,
    };
}
