using System.Net.Http.Headers;
using System.Net.Http.Json;
using Dapper;
using LibertyFinanceApi.Dtos;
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

        await RunSchemaScriptsAsync();
    }

    /// <summary>Runs every sql/ script in number order, as setup-database.ps1 does on the live database.</summary>
    public async Task RunSchemaScriptsAsync()
    {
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
            // All tests of a class count as one client: only the tests of the limits set lower ones.
            ["RateLimiting:RequestsPerMinute"] = "100000",
            ["RateLimiting:WritesPerMinute"] = "100000",
            ["RateLimiting:AuthRequestsPerMinute"] = "100000",
            ["RateLimiting:RegistrationsPerHour"] = "100000",
            // The tests write the waiting requests themselves, and nobody looks up where they came from.
            ["RequestLog:Worker"] = "false",
            ["RequestLog:Locations"] = "false",
            // Nothing of the game asks the internet for prices during the tests.
            ["Game:Worker"] = "false",
            ["Game:LiveQuotes"] = "false",
        }));
    }

    /// <summary>Outside Development the API redirects HTTP to HTTPS, so the client talks HTTPS.</summary>
    public HttpClient CreateSecureClient() =>
        CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    /// <summary>A client signed in as a new user of its own, so tests sharing the database never collide.</summary>
    public async Task<HttpClient> CreateSignedInClientAsync()
    {
        var suffix = Guid.NewGuid().ToString("N")[..12];
        var client = CreateSecureClient();
        var response = await client.PostAsJsonAsync(
            "/auth/register",
            new RegisterRequest("Test User", "user" + suffix + "@example.com", "user" + suffix, "correct horse battery"));
        response.EnsureSuccessStatusCode();
        var answer = await response.Content.ReadFromJsonAsync<AuthResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", answer!.Token);
        return client;
    }

    public static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "LibertyFinanceApi.slnx")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
