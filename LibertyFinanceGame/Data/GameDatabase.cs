using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace LibertyFinanceGame.Data;

/// <summary>Opens connections for the game. Its SQL names only tables of the schema "game" (GameIsolationTests checks it).</summary>
public sealed class GameDatabase(IConfiguration configuration)
{
    public async Task<SqlConnection> OpenAsync(CancellationToken cancellation = default)
    {
        var connection = new SqlConnection(configuration.GetConnectionString("LibertyFinance")
            ?? throw new InvalidOperationException("Connection string 'LibertyFinance' is not set."));
        await connection.OpenAsync(cancellation);
        return connection;
    }
}
