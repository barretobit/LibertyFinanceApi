using System.Data.Common;
using Dapper;
using LibertyFinanceApi.Dtos;
using Microsoft.Data.SqlClient;

namespace LibertyFinanceApi.Data;

/// <summary>Goals table, with GoalAllocations saved together with each goal. Allocated accounts must be of the same profile.</summary>
public sealed class GoalStore(DatabaseConnectionFactory connectionFactory, TimeProvider clock)
    : ProfileItemStore<GoalDto>(connectionFactory, clock, Sql)
{
    private sealed record AllocationRow(int GoalId, int AccountId, decimal SharePercent);

    public static readonly ProfileItemSql Sql = new(
        Table: "dbo.Goals",
        InProfile: "ProfileId = @ProfileId",
        Insert:
        """
        INSERT INTO dbo.Goals (ProfileId, Name, Target, Priority, CreatedAt, UpdatedAt)
        OUTPUT INSERTED.*
        VALUES (@ProfileId, @Name, @Target, @Priority, @Now, @Now)
        """,
        Update:
        """
        UPDATE dbo.Goals
        SET Name = @Name, Target = @Target, Priority = @Priority, UpdatedAt = @Now
        OUTPUT INSERTED.*
        WHERE Id = @Id AND ProfileId = @ProfileId
        """)
    {
        // Two results, the goals and then their allocations: read both with ReadListAsync.
        List =
            $"""
            SELECT * FROM dbo.Goals WHERE ProfileId = @ProfileId ORDER BY Id;
            SELECT GoalId, AccountId, SharePercent FROM dbo.GoalAllocations
            WHERE GoalId IN ({ProfileIds.Goals})
            ORDER BY GoalId, Position
            """,
        // With its allocations; the accounts stay.
        Delete =
            $"""
            SET XACT_ABORT ON;
            BEGIN TRANSACTION;
            DELETE FROM dbo.GoalAllocations WHERE GoalId = @Id AND GoalId IN ({ProfileIds.Goals});
            DELETE FROM dbo.Goals WHERE Id = @Id AND ProfileId = @ProfileId;
            COMMIT;
            """,
    };

    public override async Task<IEnumerable<GoalDto>> ListAsync(int profileId)
    {
        await using var connection = ConnectionFactory.Create();
        await using var results = await connection.QueryMultipleAsync(Sql.List, new { ProfileId = profileId });
        return await ReadListAsync(results);
    }

    /// <summary>Reads the two results of Sql.List: the goals, each with its allocations.</summary>
    public static async Task<IReadOnlyList<GoalDto>> ReadListAsync(SqlMapper.GridReader results)
    {
        var goals = await results.ReadAsync<GoalDto>();
        var allocations = (await results.ReadAsync<AllocationRow>()).ToLookup(
            row => row.GoalId,
            row => new GoalAllocationDto { AccountId = row.AccountId, SharePercent = row.SharePercent });
        return goals.Select(goal => goal with { Allocations = allocations[goal.Id!.Value].ToList() }).ToList();
    }

    public override Task<GoalDto?> CreateAsync(int profileId, GoalDto goal) =>
        SaveAsync(Sql.Insert, profileId, null, goal);

    public override Task<GoalDto?> UpdateAsync(int profileId, int id, GoalDto goal) =>
        SaveAsync(Sql.Update, profileId, id, goal);

    /// <summary>Saves the goal and its allocations, or nothing: null when the goal, or an allocated account, is not in the profile.</summary>
    private async Task<GoalDto?> SaveAsync(string insertOrUpdate, int profileId, int? id, GoalDto goal)
    {
        await using var connection = ConnectionFactory.Create();
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var saved = await connection.QuerySingleOrDefaultAsync<GoalDto>(insertOrUpdate, Parameters(profileId, id, goal), transaction);
        if (saved is null || !await SaveAllocationsAsync(connection, transaction, profileId, saved.Id!.Value, goal.Allocations))
            return null;

        await transaction.CommitAsync();
        return saved with { Allocations = goal.Allocations };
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
            WHERE @AccountId IN ({ProfileIds.Accounts})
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
