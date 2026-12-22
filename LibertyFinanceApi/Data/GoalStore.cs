using System.Data.Common;
using Dapper;
using LibertyFinanceApi.Dtos;
using Microsoft.Data.SqlClient;

namespace LibertyFinanceApi.Data;

/// <summary>Goals table, with GoalAllocations saved together with each goal. Allocated accounts must be of the same profile.</summary>
public sealed class GoalStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
{
    private sealed record AllocationRow(int GoalId, int AccountId, decimal SharePercent);

    /// <summary>The goals of profile @ProfileId, then their allocations: read both with ReadListAsync. Also part of ProfileDataStore's batch.</summary>
    public const string ListSql =
        """
        SELECT * FROM dbo.Goals WHERE ProfileId = @ProfileId ORDER BY Id;
        SELECT GoalId, AccountId, SharePercent FROM dbo.GoalAllocations
        WHERE GoalId IN (SELECT Id FROM dbo.Goals WHERE ProfileId = @ProfileId)
        ORDER BY GoalId, Position
        """;

    public async Task<IEnumerable<GoalDto>> ListAsync(int profileId)
    {
        await using var connection = connectionFactory.Create();
        await using var results = await connection.QueryMultipleAsync(ListSql, new { ProfileId = profileId });
        return await ReadListAsync(results);
    }

    /// <summary>Reads the two results of ListSql: the goals, each with its allocations.</summary>
    public static async Task<IReadOnlyList<GoalDto>> ReadListAsync(SqlMapper.GridReader results)
    {
        var goals = await results.ReadAsync<GoalDto>();
        var allocations = (await results.ReadAsync<AllocationRow>()).ToLookup(
            row => row.GoalId,
            row => new GoalAllocationDto { AccountId = row.AccountId, SharePercent = row.SharePercent });
        return goals.Select(goal => goal with { Allocations = allocations[goal.Id!.Value].ToList() }).ToList();
    }

    /// <summary>Null when an allocated account is not in the profile.</summary>
    public async Task<GoalDto?> CreateAsync(int profileId, GoalDto goal)
    {
        await using var connection = connectionFactory.Create();
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var created = await connection.QuerySingleAsync<GoalDto>(
            """
            INSERT INTO dbo.Goals (ProfileId, Name, Target, Priority, CreatedAt, UpdatedAt)
            OUTPUT INSERTED.*
            VALUES (@ProfileId, @Name, @Target, @Priority, @Now, @Now)
            """,
            new { ProfileId = profileId, goal.Name, goal.Target, goal.Priority, Now = clock.GetUtcNow().UtcDateTime },
            transaction);
        if (!await SaveAllocationsAsync(connection, transaction, profileId, created.Id!.Value, goal.Allocations))
            return null;

        await transaction.CommitAsync();
        return created with { Allocations = goal.Allocations };
    }

    /// <summary>Null when the goal, or an allocated account, is not in the profile.</summary>
    public async Task<GoalDto?> UpdateAsync(int profileId, int id, GoalDto goal)
    {
        await using var connection = connectionFactory.Create();
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var updated = await connection.QuerySingleOrDefaultAsync<GoalDto>(
            """
            UPDATE dbo.Goals
            SET Name = @Name, Target = @Target, Priority = @Priority, UpdatedAt = @Now
            OUTPUT INSERTED.*
            WHERE Id = @Id AND ProfileId = @ProfileId
            """,
            new { Id = id, ProfileId = profileId, goal.Name, goal.Target, goal.Priority, Now = clock.GetUtcNow().UtcDateTime },
            transaction);
        if (updated is null || !await SaveAllocationsAsync(connection, transaction, profileId, id, goal.Allocations))
            return null;

        await transaction.CommitAsync();
        return updated with { Allocations = goal.Allocations };
    }

    /// <summary>Deletes the goal with its allocations; the accounts stay. False when it is not in the profile.</summary>
    public async Task<bool> DeleteAsync(int profileId, int id)
    {
        await using var connection = connectionFactory.Create();
        var deleted = await connection.QuerySingleAsync<int>(
            """
            DELETE FROM dbo.GoalAllocations WHERE GoalId IN (SELECT Id FROM dbo.Goals WHERE Id = @Id AND ProfileId = @ProfileId);
            DELETE FROM dbo.Goals WHERE Id = @Id AND ProfileId = @ProfileId;
            SELECT @@ROWCOUNT;
            """,
            new { Id = id, ProfileId = profileId });
        return deleted > 0;
    }

    /// <summary>Replaces the goal's allocations, in list order. False when an account is not in the profile.</summary>
    private static async Task<bool> SaveAllocationsAsync(
        SqlConnection connection, DbTransaction transaction, int profileId, int goalId, IReadOnlyList<GoalAllocationDto> allocations)
    {
        await connection.ExecuteAsync("DELETE FROM dbo.GoalAllocations WHERE GoalId = @GoalId", new { GoalId = goalId }, transaction);
        var saved = await connection.ExecuteAsync(
            $"""
            INSERT INTO dbo.GoalAllocations (GoalId, AccountId, SharePercent, Position)
            SELECT @GoalId, @AccountId, @SharePercent, @Position
            WHERE @AccountId IN ({ProfileSql.AccountIds})
            """,
            allocations.Select((allocation, index) => new
            {
                GoalId = goalId,
                ProfileId = profileId,
                allocation.AccountId,
                allocation.SharePercent,
                Position = index + 1,
            }),
            transaction);
        return saved == allocations.Count;
    }
}
