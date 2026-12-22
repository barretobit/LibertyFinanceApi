using Dapper;
using LibertyFinanceApi.Dtos;

namespace LibertyFinanceApi.Data;

/// <summary>
/// A profile and several of its lists in one trip to the database: a page needs up to seven
/// lists, and a request for each would check the session and the profile every time.
/// Each list is the one its own store answers with.
/// </summary>
public sealed class ProfileDataStore(DatabaseConnectionFactory connectionFactory)
{
    private sealed record Collection(string ListSql, Func<SqlMapper.GridReader, Task<object>> ReadAsync);

    // By the name the collection has in the URL: /profiles/{profileId}/{name}.
    private static readonly Dictionary<string, Collection> Collections = new()
    {
        ["custodians"] = ListOf<CustodianDto>(CustodianStore.ListSql),
        ["portfolios"] = ListOf<PortfolioDto>(PortfolioStore.ListSql),
        ["accounts"] = ListOf<AccountDto>(AccountStore.ListSql),
        ["transactions"] = ListOf<TransactionDto>(TransactionStore.ListSql),
        ["assets"] = ListOf<AssetDto>(AssetStore.ListSql),
        ["asset-history"] = ListOf<AssetHistoryDto>(AssetHistoryStore.ListSql),
        ["incomes"] = ListOf<IncomeDto>(IncomeStore.ListSql),
        ["expenses"] = ListOf<ExpenseDto>(ExpenseStore.ListSql),
        ["debts"] = ListOf<DebtDto>(DebtStore.ListSql),
        ["goals"] = new Collection(GoalStore.ListSql, async results => await GoalStore.ReadListAsync(results)),
    };

    public static bool IsCollection(string name) => Collections.ContainsKey(name);

    /// <summary>
    /// The profile with the named collections (each must pass IsCollection). Null when it is
    /// not a profile of the user: the batch then stops before it reads any list.
    /// </summary>
    public async Task<ProfileDataResponse?> FindAsync(int userId, int profileId, IReadOnlyCollection<string> collectionNames)
    {
        // Only the fixed SQL above goes into the batch, never text from the request.
        var statements = collectionNames.Select(name => Collections[name].ListSql + ";");
        var batch =
            "SELECT * FROM dbo.Profiles WHERE Id = @ProfileId AND UserId = @UserId;\n" +
            "IF @@ROWCOUNT = 0 RETURN;\n" +
            string.Join("\n", statements);

        await using var connection = connectionFactory.Create();
        await using var results = await connection.QueryMultipleAsync(batch, new { ProfileId = profileId, UserId = userId });
        var profile = await results.ReadSingleOrDefaultAsync<ProfileDto>();
        if (profile is null) return null;

        var lists = new Dictionary<string, object>();
        foreach (var name in collectionNames)
            lists[name] = await Collections[name].ReadAsync(results);
        return new ProfileDataResponse(profile, lists);
    }

    private static Collection ListOf<T>(string listSql) => new(listSql, async results => await results.ReadAsync<T>());
}
