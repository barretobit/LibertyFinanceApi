using Dapper;
using LibertyFinanceApi.Dtos;

namespace LibertyFinanceApi.Data;

/// <summary>Expenses table.</summary>
public sealed class ExpenseStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
{
    /// <summary>The list of profile @ProfileId. Also part of ProfileDataStore's batch.</summary>
    public const string ListSql = "SELECT * FROM dbo.Expenses WHERE ProfileId = @ProfileId ORDER BY Id";

    public async Task<IEnumerable<ExpenseDto>> ListAsync(int profileId)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QueryAsync<ExpenseDto>(
            ListSql,
            new { ProfileId = profileId });
    }

    /// <summary>The new expense.</summary>
    public async Task<ExpenseDto?> CreateAsync(int profileId, ExpenseDto expense)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<ExpenseDto>(
            """
            INSERT INTO dbo.Expenses (ProfileId, Year, Description, Amount, Currency, Frequency, PaymentMonth, Notes, CreatedAt, UpdatedAt)
            OUTPUT INSERTED.*
            VALUES (@ProfileId, @Year, @Description, @Amount, @Currency, @Frequency, @PaymentMonth, @Notes, @Now, @Now)
            """,
            ProfileSql.Parameters(expense, profileId, clock));
    }

    /// <summary>Null when it is not in the profile.</summary>
    public async Task<ExpenseDto?> UpdateAsync(int profileId, int id, ExpenseDto expense)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<ExpenseDto>(
            """
            UPDATE dbo.Expenses
            SET Year = @Year, Description = @Description, Amount = @Amount, Currency = @Currency,
                Frequency = @Frequency, PaymentMonth = @PaymentMonth, Notes = @Notes, UpdatedAt = @Now
            OUTPUT INSERTED.*
            WHERE Id = @Id AND ProfileId = @ProfileId
            """,
            ProfileSql.Parameters(expense with { Id = id }, profileId, clock));
    }

    /// <summary>False when it is not in the profile.</summary>
    public async Task<bool> DeleteAsync(int profileId, int id)
    {
        await using var connection = connectionFactory.Create();
        var deleted = await connection.ExecuteAsync(
            "DELETE FROM dbo.Expenses WHERE Id = @Id AND ProfileId = @ProfileId",
            new { Id = id, ProfileId = profileId });
        return deleted > 0;
    }
}
