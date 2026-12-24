using Dapper;
using LibertyFinanceApi.Dtos;

namespace LibertyFinanceApi.Data;

/// <summary>
/// Reads and writes one list of a profile: accounts, debts, goals and so on. Each list has its own
/// small store with its SQL. Every query keeps to the rows of the profile (see ProfileIds).
/// </summary>
public abstract class ProfileItemStore<T>(DatabaseConnectionFactory connectionFactory, TimeProvider clock, ProfileItemSql sql)
    where T : class, IProfileItem
{
    public int MaximumRows => sql.MaximumRows;

    protected DatabaseConnectionFactory ConnectionFactory => connectionFactory;

    public virtual async Task<IEnumerable<T>> ListAsync(int profileId)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QueryAsync<T>(sql.List, new { ProfileId = profileId });
    }

    /// <summary>Whether the profile has as many rows as it can have.</summary>
    public async Task<bool> IsFullAsync(int profileId)
    {
        await using var connection = connectionFactory.Create();
        return await connection.ExecuteScalarAsync<int>(sql.Count, new { ProfileId = profileId }) >= sql.MaximumRows;
    }

    /// <summary>The new item. Null when it points to something that is not in the profile, such as another profile's account.</summary>
    public virtual async Task<T?> CreateAsync(int profileId, T item)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<T>(sql.Insert, Parameters(profileId, null, item));
    }

    /// <summary>The changed item. Null when it, or something it points to, is not in the profile.</summary>
    public virtual async Task<T?> UpdateAsync(int profileId, int id, T item)
    {
        await using var connection = connectionFactory.Create();
        return await connection.QuerySingleOrDefaultAsync<T>(sql.Update, Parameters(profileId, id, item));
    }

    /// <summary>False when it is not in the profile.</summary>
    public async Task<bool> DeleteAsync(int profileId, int id)
    {
        await using var connection = connectionFactory.Create();
        return await connection.ExecuteAsync(sql.Delete, new { ProfileId = profileId, Id = id, Now = Now() }) > 0;
    }

    /// <summary>The item's fields as SQL parameters, plus the ids from the URL (never the body's) and the API clock.</summary>
    protected DynamicParameters Parameters(int profileId, int? id, T item)
    {
        var parameters = new DynamicParameters(item);
        parameters.Add("ProfileId", profileId);
        parameters.Add("Id", id);
        parameters.Add("Now", Now());
        return parameters;
    }

    /// <summary>Whether the query, about row @Id of profile @ProfileId, finds anything.</summary>
    protected async Task<bool> AnyAsync(string query, int profileId, int id)
    {
        await using var connection = connectionFactory.Create();
        return await connection.ExecuteScalarAsync<int>($"SELECT CASE WHEN EXISTS ({query}) THEN 1 ELSE 0 END", new { ProfileId = profileId, Id = id }) == 1;
    }

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;
}
