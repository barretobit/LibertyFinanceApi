using Dapper;
using LibertyFinanceApi.Dtos;

namespace LibertyFinanceApi.Data;

/// <summary>Transactions table. The account must be of the same profile.</summary>
public sealed class TransactionStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
{
    /// <summary>The list of profile @ProfileId. Also part of ProfileDataStore's batch.</summary>
    public const string ListSql = $"SELECT * FROM dbo.Transactions WHERE AccountId IN ({ProfileSql.AccountIds}) ORDER BY Id";

    public async Task<IEnumerable<TransactionDto>> ListAsync(int profileId)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QueryAsync<TransactionDto>(
            ListSql,
            new { ProfileId = profileId });
    }

    /// <summary>Null when the account is not in the profile, or is disabled.</summary>
    public async Task<TransactionDto?> CreateAsync(int profileId, TransactionDto transaction)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<TransactionDto>(
            $"""
            INSERT INTO dbo.Transactions (AccountId, Type, Date, Amount, Symbol, Quantity, UnitPrice, Fee, Notes, CreatedAt, UpdatedAt)
            OUTPUT INSERTED.*
            SELECT @AccountId, @Type, @Date, @Amount, @Symbol, @Quantity, @UnitPrice, @Fee, @Notes, @Now, @Now
            WHERE @AccountId IN ({ProfileSql.ActiveAccountIds})
            """,
            ProfileSql.Parameters(transaction, profileId, clock));
    }

    /// <summary>Null when the transaction, or the account it points to, is not in the profile.</summary>
    public async Task<TransactionDto?> UpdateAsync(int profileId, int id, TransactionDto transaction)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<TransactionDto>(
            $"""
            UPDATE dbo.Transactions
            SET AccountId = @AccountId, Type = @Type, Date = @Date, Amount = @Amount, Symbol = @Symbol,
                Quantity = @Quantity, UnitPrice = @UnitPrice, Fee = @Fee, Notes = @Notes, UpdatedAt = @Now
            OUTPUT INSERTED.*
            WHERE Id = @Id AND AccountId IN ({ProfileSql.AccountIds}) AND @AccountId IN ({ProfileSql.AccountIds})
            """,
            ProfileSql.Parameters(transaction with { Id = id }, profileId, clock));
    }

    /// <summary>False when it is not in the profile.</summary>
    public async Task<bool> DeleteAsync(int profileId, int id)
    {
        await using var connection = connectionFactory.Create();
        var deleted = await connection.ExecuteAsync(
            $"DELETE FROM dbo.Transactions WHERE Id = @Id AND AccountId IN ({ProfileSql.AccountIds})",
            new { Id = id, ProfileId = profileId });
        return deleted > 0;
    }
}
