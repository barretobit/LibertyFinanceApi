using Dapper;
using LibertyFinanceApi.Dtos;

namespace LibertyFinanceApi.Data;

/// <summary>Incomes table.</summary>
public sealed class IncomeStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
{
    /// <summary>The list of profile @ProfileId. Also part of ProfileDataStore's batch.</summary>
    public const string ListSql = "SELECT * FROM dbo.Incomes WHERE ProfileId = @ProfileId ORDER BY Id";

    public async Task<IEnumerable<IncomeDto>> ListAsync(int profileId)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QueryAsync<IncomeDto>(
            ListSql,
            new { ProfileId = profileId });
    }

    /// <summary>The new income.</summary>
    public async Task<IncomeDto?> CreateAsync(int profileId, IncomeDto income)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<IncomeDto>(
            """
            INSERT INTO dbo.Incomes (ProfileId, Month, Date, Source, Amount, Currency, Notes, CreatedAt, UpdatedAt)
            OUTPUT INSERTED.*
            VALUES (@ProfileId, @Month, @Date, @Source, @Amount, @Currency, @Notes, @Now, @Now)
            """,
            ProfileSql.Parameters(income, profileId, clock));
    }

    /// <summary>Null when it is not in the profile.</summary>
    public async Task<IncomeDto?> UpdateAsync(int profileId, int id, IncomeDto income)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<IncomeDto>(
            """
            UPDATE dbo.Incomes
            SET Month = @Month, Date = @Date, Source = @Source, Amount = @Amount, Currency = @Currency,
                Notes = @Notes, UpdatedAt = @Now
            OUTPUT INSERTED.*
            WHERE Id = @Id AND ProfileId = @ProfileId
            """,
            ProfileSql.Parameters(income with { Id = id }, profileId, clock));
    }

    /// <summary>False when it is not in the profile.</summary>
    public async Task<bool> DeleteAsync(int profileId, int id)
    {
        await using var connection = connectionFactory.Create();
        var deleted = await connection.ExecuteAsync(
            "DELETE FROM dbo.Incomes WHERE Id = @Id AND ProfileId = @ProfileId",
            new { Id = id, ProfileId = profileId });
        return deleted > 0;
    }
}
