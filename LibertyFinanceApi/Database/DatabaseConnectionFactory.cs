using Microsoft.Data.SqlClient;

namespace LibertyFinanceApi.Database;

/// <summary>
/// Opens connections to the LibertyFinance database. The connection string is read
/// from configuration ("ConnectionStrings:LibertyFinance") and never lives in git.
/// </summary>
public sealed class DatabaseConnectionFactory(IConfiguration configuration)
{
    public const string ConnectionStringName = "LibertyFinance";

    public SqlConnection Create()
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("Connection string '" + ConnectionStringName + "' is not set.");
        return new SqlConnection(connectionString);
    }
}
