namespace LibertyFinanceApi.Data;

/// <summary>
/// What is different in the SQL of each list of a profile; the rest is the same for all.
/// InProfile is the condition that keeps a query to the rows of profile @ProfileId. Insert and Update
/// answer the saved row (OUTPUT INSERTED.*), or nothing when it points to a row of another profile.
/// </summary>
public sealed record ProfileItemSql(string Table, string InProfile, string Insert, string Update)
{
    /// <summary>The most rows a profile can have, far above real use: no user can fill the database.</summary>
    public int MaximumRows { get; init; } = 1000;

    public string List { get; init; } = $"SELECT * FROM {Table} WHERE {InProfile} ORDER BY Id";
    public string Delete { get; init; } = $"DELETE FROM {Table} WHERE Id = @Id AND {InProfile}";
    public string Count { get; } = $"SELECT COUNT(*) FROM {Table} WHERE {InProfile}";
}
