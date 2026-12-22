using Dapper;
using LibertyFinanceApi.Dtos;

namespace LibertyFinanceApi.Data;

/// <summary>Debts table.</summary>
public sealed class DebtStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
{
    /// <summary>The list of profile @ProfileId. Also part of ProfileDataStore's batch.</summary>
    public const string ListSql = "SELECT * FROM dbo.Debts WHERE ProfileId = @ProfileId ORDER BY Id";

    public async Task<IEnumerable<DebtDto>> ListAsync(int profileId)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QueryAsync<DebtDto>(
            ListSql,
            new { ProfileId = profileId });
    }

    /// <summary>The new debt.</summary>
    public async Task<DebtDto?> CreateAsync(int profileId, DebtDto debt)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<DebtDto>(
            """
            INSERT INTO dbo.Debts (ProfileId, Description, Person, Direction, Amount, Currency, Date, Notes, CreatedAt, UpdatedAt)
            OUTPUT INSERTED.*
            VALUES (@ProfileId, @Description, @Person, @Direction, @Amount, @Currency, @Date, @Notes, @Now, @Now)
            """,
            ProfileSql.Parameters(debt, profileId, clock));
    }

    /// <summary>Null when it is not in the profile.</summary>
    public async Task<DebtDto?> UpdateAsync(int profileId, int id, DebtDto debt)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<DebtDto>(
            """
            UPDATE dbo.Debts
            SET Description = @Description, Person = @Person, Direction = @Direction, Amount = @Amount,
                Currency = @Currency, Date = @Date, Notes = @Notes, UpdatedAt = @Now
            OUTPUT INSERTED.*
            WHERE Id = @Id AND ProfileId = @ProfileId
            """,
            ProfileSql.Parameters(debt with { Id = id }, profileId, clock));
    }

    /// <summary>False when it is not in the profile.</summary>
    public async Task<bool> DeleteAsync(int profileId, int id)
    {
        await using var connection = connectionFactory.Create();
        var deleted = await connection.ExecuteAsync(
            "DELETE FROM dbo.Debts WHERE Id = @Id AND ProfileId = @ProfileId",
            new { Id = id, ProfileId = profileId });
        return deleted > 0;
    }
}
