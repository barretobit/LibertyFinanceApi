using Dapper;
using LibertyFinanceApi.Dtos;

namespace LibertyFinanceApi.Data;

/// <summary>Custodians table: banks, brokers and other institutions that hold accounts.</summary>
public sealed class CustodianStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
{
    /// <summary>The list of profile @ProfileId. Also part of ProfileDataStore's batch.</summary>
    public const string ListSql = "SELECT * FROM dbo.Custodians WHERE ProfileId = @ProfileId ORDER BY Id";

    public async Task<IEnumerable<CustodianDto>> ListAsync(int profileId)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QueryAsync<CustodianDto>(
            ListSql,
            new { ProfileId = profileId });
    }

    /// <summary>The new custodian.</summary>
    public async Task<CustodianDto?> CreateAsync(int profileId, CustodianDto custodian)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<CustodianDto>(
            """
            INSERT INTO dbo.Custodians (ProfileId, Name, Notes, CreatedAt, UpdatedAt)
            OUTPUT INSERTED.*
            VALUES (@ProfileId, @Name, @Notes, @Now, @Now)
            """,
            ProfileSql.Parameters(custodian, profileId, clock));
    }

    /// <summary>Null when it is not in the profile.</summary>
    public async Task<CustodianDto?> UpdateAsync(int profileId, int id, CustodianDto custodian)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<CustodianDto>(
            """
            UPDATE dbo.Custodians
            SET Name = @Name, Notes = @Notes, UpdatedAt = @Now
            OUTPUT INSERTED.*
            WHERE Id = @Id AND ProfileId = @ProfileId
            """,
            ProfileSql.Parameters(custodian with { Id = id }, profileId, clock));
    }

    /// <summary>Removes the custodian from its accounts first: the accounts stay. False when it is not in the profile.</summary>
    public async Task<bool> DeleteAsync(int profileId, int id)
    {
        await using var connection = connectionFactory.Create();
        var deleted = await connection.QuerySingleAsync<int>(
            $"""
            UPDATE dbo.Accounts SET CustodianId = NULL, UpdatedAt = @Now
            WHERE CustodianId = @Id AND PortfolioId IN ({ProfileSql.PortfolioIds});
            DELETE FROM dbo.Custodians WHERE Id = @Id AND ProfileId = @ProfileId;
            SELECT @@ROWCOUNT;
            """,
            new { Id = id, ProfileId = profileId, Now = clock.GetUtcNow().UtcDateTime });
        return deleted > 0;
    }
}
