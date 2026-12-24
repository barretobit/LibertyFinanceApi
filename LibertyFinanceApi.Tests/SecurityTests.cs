using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Dapper;
using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LibertyFinanceApi.Tests;

/// <summary>What a stranger can do: nothing but a few public addresses, and not often.</summary>
public sealed class SecurityTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private WebApplicationFactory<Program> ServerWith(string setting, int value) => factory.WithWebHostBuilder(builder =>
        builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["RateLimiting:" + setting] = value.ToString() })));

    private static HttpClient ClientOf(WebApplicationFactory<Program> server) =>
        server.CreateClient(new() { BaseAddress = new Uri("https://localhost") });

    private async Task<int> CountLogsAsync(string? path = null)
    {
        await using var connection = new SqlConnection(factory.ConnectionString);
        return await connection.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.Logs WHERE @path IS NULL OR Path = @path", new { path });
    }

    // Adding a public endpoint is a decision: it then also belongs in this list.
    [Fact]
    public void OnlyTheseEndpoints_ArePublic()
    {
        var publicEndpoints = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .Select(endpoint => "/" + endpoint.RoutePattern.RawText!.TrimStart('/'))
            .Order();

        Assert.Equal(["/", "/auth/login", "/auth/logout", "/auth/register"], publicEndpoints);
    }

    [Theory]
    [InlineData("/profiles")]
    [InlineData("/profiles/1/accounts")]
    [InlineData("/preferences")]
    [InlineData("/style")]
    [InlineData("/game/player")]
    [InlineData("/no-such-address")]
    public async Task WithoutSession_EverythingElseAnswers401(string path)
    {
        var response = await factory.CreateSecureClient().GetAsync(path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/profiles")]
    public async Task EveryAnswer_HasTheSecurityHeaders(string path)
    {
        var response = await factory.CreateSecureClient().GetAsync(path);

        Assert.True(response.Headers.CacheControl!.NoStore);
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Contains("default-src 'none'", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
    }

    [Fact]
    public async Task TooManyRequests_AreRefusedBeforeTheDatabaseIsAsked()
    {
        await using var strict = ServerWith("RequestsPerMinute", 3);
        var client = ClientOf(strict);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", SessionStore.NewKey());
        for (var request = 0; request < 3; request++) Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/profiles")).StatusCode);
        var logsBefore = await CountLogsAsync();

        // Another key, another address: it is still the same client.
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", SessionStore.NewKey());
        var refused = await client.GetAsync("/auth/me");

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.InRange(refused.Headers.RetryAfter!.Delta!.Value.TotalSeconds, 1, 60);
        Assert.StartsWith("Too many requests. Try again in ", (await refused.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);
        Assert.Equal(logsBefore, await CountLogsAsync());
    }

    [Fact]
    public async Task Writes_HaveALowerLimitThanReads()
    {
        await using var strict = ServerWith("WritesPerMinute", 2);
        var client = ClientOf(strict);
        client.DefaultRequestHeaders.Authorization = (await factory.CreateSignedInClientAsync()).DefaultRequestHeaders.Authorization;
        for (var write = 0; write < 2; write++)
            Assert.Equal(HttpStatusCode.NoContent, (await client.PutAsJsonAsync("/preferences", new { })).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.PutAsJsonAsync("/preferences", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/preferences")).StatusCode);
    }

    [Fact]
    public async Task Registrations_AreLimitedPerHour()
    {
        await using var strict = ServerWith("RegistrationsPerHour", 1);
        var client = ClientOf(strict);
        // One that fails counts too, or a stranger could try out which emails are taken.
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/auth/register", new RegisterRequest("", "", "", ""))).StatusCode);

        var refused = await client.PostAsJsonAsync("/auth/register", new RegisterRequest("", "", "", ""));

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Contains("minutes", (await refused.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);
    }

    [Fact]
    public async Task UnknownAddresses_AreNotWrittenInTheLogs()
    {
        await factory.CreateSecureClient().GetAsync("/wp-login.php");
        await (await factory.CreateSignedInClientAsync()).GetAsync("/wp-login.php");

        Assert.Equal(0, await CountLogsAsync("/wp-login.php"));
    }

    [Fact]
    public async Task Logs_TakeOnlySoManyRowsADay_ButAFloodOfUserErrorsHidesNoCrash()
    {
        await using var connection = new SqlConnection(factory.ConnectionString);
        await connection.ExecuteAsync(
            """
            INSERT INTO dbo.Logs (CreatedAt, IsMachine, StatusCode, Method, Path, Message)
            SELECT TOP (@Rows) SYSUTCDATETIME(), 0, 401, 'GET', '/flood', 'Flood' FROM sys.all_columns
            """,
            new { Rows = LogStore.MaximumPerDay });
        try
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var store = scope.ServiceProvider.GetRequiredService<LogStore>();
            await store.AddAsync(new LogEntry(IsMachine: false, 401, "GET", "/after-flood", null, "User error", null));
            await store.AddAsync(new LogEntry(IsMachine: true, 500, "GET", "/after-flood", null, "Crash", "Stack trace"));

            Assert.Equal("Crash", await connection.QuerySingleAsync<string>("SELECT Message FROM dbo.Logs WHERE Path = '/after-flood'"));
        }
        finally
        {
            await connection.ExecuteAsync("DELETE FROM dbo.Logs WHERE Path = '/flood'");
        }
    }
}
