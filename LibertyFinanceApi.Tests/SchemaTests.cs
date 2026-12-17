using Dapper;
using Microsoft.Data.SqlClient;

namespace LibertyFinanceApi.Tests;

public sealed class SchemaTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    // setup-database.ps1 runs every script each time, so each must be safe to run again.
    [Fact]
    public async Task Scripts_CanRunAgainOnAnExistingDatabase()
    {
        await factory.RunSchemaScriptsAsync();

        await using var connection = new SqlConnection(factory.ConnectionString);
        var tables = (await connection.QueryAsync<string>("SELECT name FROM sys.tables")).ToHashSet();
        Assert.Contains("Accounts", tables);
        Assert.Contains("GoalAllocations", tables);
    }
}
