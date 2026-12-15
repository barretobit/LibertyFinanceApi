using Dapper;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace LibertyFinanceApi.Tests;

/// <summary>
/// Starts the API against a fresh LocalDB database built from the sql/ scripts,
/// and drops that database when the tests are done.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private const string LocalDatabaseServer = @"Server=(localdb)\MSSQLLocalDB;Integrated Security=true;TrustServerCertificate=true";

    // Generated here, never from input, so it is safe inside the CREATE / DROP DATABASE text.
    private readonly string databaseName = "LibertyFinanceApiTests_" + Guid.NewGuid().ToString("N");

    public string ConnectionString => LocalDatabaseServer + ";Database=" + databaseName;

    public async Task InitializeAsync()
    {
        await using (var masterConnection = new SqlConnection(LocalDatabaseServer + ";Database=master"))
            await masterConnection.ExecuteAsync("CREATE DATABASE [" + databaseName + "]");

        await using var connection = new SqlConnection(ConnectionString);
        foreach (var scriptPath in Directory.GetFiles(Path.Combine(FindRepositoryRoot(), "sql"), "*.sql").Order())
            await connection.ExecuteAsync(await File.ReadAllTextAsync(scriptPath));
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        await DisposeAsync();
        SqlConnection.ClearAllPools();
        await using var masterConnection = new SqlConnection(LocalDatabaseServer + ";Database=master");
        await masterConnection.ExecuteAsync(
            "ALTER DATABASE [" + databaseName + "] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [" + databaseName + "]");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:LibertyFinance"] = ConnectionString,
            ["RateLimiting:AuthRequestsPerMinute"] = "1000",
        }));
    }

    /// <summary>Outside Development the API redirects HTTP to HTTPS, so the client talks HTTPS.</summary>
    public HttpClient CreateSecureClient() =>
        CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "LibertyFinanceApi.slnx")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
