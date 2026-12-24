using System.Net;
using System.Net.Http.Json;
using Dapper;
using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using LibertyFinanceApi.Monitoring;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LibertyFinanceApi.Tests;

/// <summary>The Requests table: who used the API, and from where. Each test calls an address of its own to find its rows.</summary>
public sealed class RequestLogTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Website = "https://barretobit.github.io";

    private sealed record RequestRow(string Source, string? Origin, string Method, string Path, int StatusCode, int? UserId, string ClientAddress, string? UserAgent);

    private async Task<List<RequestRow>> WrittenRowsAsync(string path)
    {
        await factory.Services.GetRequiredService<RequestLog>().WriteAsync();
        await using var connection = new SqlConnection(factory.ConnectionString);
        return (await connection.QueryAsync<RequestRow>(
            "SELECT Source, Origin, Method, Path, StatusCode, UserId, ClientAddress, UserAgent FROM dbo.Requests WHERE Path = @path ORDER BY Id",
            new { path })).ToList();
    }

    private async Task<T> QueryAsync<T>(string sql, object? parameters = null)
    {
        await using var connection = new SqlConnection(factory.ConnectionString);
        return (await connection.ExecuteScalarAsync<T>(sql, parameters))!;
    }

    private async Task RunStoreAsync<TStore>(Func<TStore, Task> work) where TStore : notnull
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await work(scope.ServiceProvider.GetRequiredService<TStore>());
    }

    private static HttpRequestMessage Request(HttpMethod method, string path, string? origin)
    {
        var request = new HttpRequestMessage(method, path);
        if (origin is not null) request.Headers.Add("Origin", origin);
        return request;
    }

    private static RequestEntry Entry(string path, DateTime createdAt, int statusCode = 200, string address = "203.0.113.7") => new()
    {
        CreatedAt = createdAt,
        Source = RequestSource.NoWebsite,
        Origin = null,
        Method = "GET",
        Path = path,
        StatusCode = statusCode,
        DurationMs = 1,
        UserId = null,
        ClientAddress = address,
        UserAgent = null,
    };

    [Fact]
    public async Task Request_OfASignedInUser_IsWrittenWithoutItsQueryString()
    {
        var client = await factory.CreateSignedInClientAsync();
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Test/1.0");
        var user = await client.GetFromJsonAsync<UserResponse>("/auth/me");

        await client.SendAsync(Request(HttpMethod.Get, "/preferences?secret=1", Website));

        var row = Assert.Single(await WrittenRowsAsync("/preferences"));
        Assert.Equal(new RequestRow("LibertyFinance", Website, "GET", "/preferences", 200, user!.Id, "unknown", "Test/1.0"), row);
    }

    [Theory]
    [InlineData("https://another.example", "Other website")]
    [InlineData("https://barretobit.github.io.another.example", "Other website")]
    [InlineData("null", "Other website")]
    [InlineData(null, "No website")]
    public async Task Request_FromElsewhere_IsToldApart(string? origin, string source)
    {
        var path = "/nothing-here/" + Guid.NewGuid();
        await factory.CreateSecureClient().SendAsync(Request(HttpMethod.Get, path, origin));

        var row = Assert.Single(await WrittenRowsAsync(path));
        Assert.Equal(source, row.Source);
        Assert.Equal(origin, row.Origin);
        Assert.Null(row.UserId);
    }

    [Theory]
    [InlineData(Website, 0)]
    [InlineData("https://another.example", 1)]
    public async Task Preflight_IsWrittenOnlyForOtherWebsites(string origin, int rows)
    {
        var path = "/preflight/" + Guid.NewGuid();
        var request = Request(HttpMethod.Options, path, origin);
        request.Headers.Add("Access-Control-Request-Method", "GET");
        await factory.CreateSecureClient().SendAsync(request);

        Assert.Equal(rows, (await WrittenRowsAsync(path)).Count);
    }

    [Fact]
    public async Task LongTexts_AreCutToTheirColumn()
    {
        var path = "/long/" + new string('x', 1000);
        var request = Request(HttpMethod.Get, path, "https://" + new string('y', 500) + ".example");
        request.Headers.TryAddWithoutValidation("User-Agent", new string('z', 2000));
        await factory.CreateSecureClient().SendAsync(request);

        var row = Assert.Single(await WrittenRowsAsync(path[..RequestEntry.PathLength]));
        Assert.Equal(RequestEntry.OriginLength, row.Origin!.Length);
        Assert.Equal(RequestEntry.UserAgentLength, row.UserAgent!.Length);
    }

    [Fact]
    public async Task RefusedRequests_AreWrittenOncePerClient()
    {
        var log = factory.Services.GetRequiredService<RequestLog>();
        for (var request = 0; request < 50; request++)
        {
            log.Add(Entry("/flood", DateTime.UtcNow, 429, "203.0.113.7"));
            log.Add(Entry("/flood", DateTime.UtcNow, 429, "203.0.113.8"));
        }

        Assert.Equal(["203.0.113.7", "203.0.113.8"], (await WrittenRowsAsync("/flood")).Select(row => row.ClientAddress).Order());
    }

    [Fact]
    public async Task ADay_TakesOnlySoManyRows_AndOldRowsAreDeleted()
    {
        var now = DateTime.UtcNow;
        await QueryAsync<int>("DELETE FROM dbo.Requests");
        await RunStoreAsync<RequestStore>(store => store.AddAsync([Entry("/old", now.AddDays(-91)), Entry("/recent", now.AddDays(-89))]));

        await RunStoreAsync<RequestStore>(store => store.AddAsync(Enumerable.Repeat(Entry("/today", now), RequestStore.MaximumPerDay - 1).ToList()));
        await RunStoreAsync<RequestStore>(store => store.AddAsync([Entry("/today", now), Entry("/too-many", now)]));
        await RunStoreAsync<RequestStore>(store => store.AddAsync([Entry("/too-many", now)]));
        Assert.Equal(RequestStore.MaximumPerDay, await QueryAsync<int>("SELECT COUNT(*) FROM dbo.Requests WHERE Path = '/today'"));
        Assert.Equal(0, await QueryAsync<int>("SELECT COUNT(*) FROM dbo.Requests WHERE Path = '/too-many'"));

        await RunStoreAsync<RequestStore>(store => store.DeleteOldAsync());
        Assert.Equal(0, await QueryAsync<int>("SELECT COUNT(*) FROM dbo.Requests WHERE Path = '/old'"));
        Assert.Equal(1, await QueryAsync<int>("SELECT COUNT(*) FROM dbo.Requests WHERE Path = '/recent'"));
        await QueryAsync<int>("DELETE FROM dbo.Requests");
    }

    [Fact]
    public async Task WaitingRequests_AreWrittenWhenTheApiStops()
    {
        var path = "/stopping/" + Guid.NewGuid();
        await using (var server = factory.WithWebHostBuilder(builder => builder.ConfigureAppConfiguration((_, configuration) =>
            configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["RequestLog:Worker"] = "true" }))))
        {
            await server.CreateClient(new() { BaseAddress = new Uri("https://localhost") }).GetAsync(path);
        }

        Assert.Equal(1, await QueryAsync<int>("SELECT COUNT(*) FROM dbo.Requests WHERE Path = @path", new { path }));
    }

    [Fact]
    public async Task DeletedUser_TakesTheirRequestsAlong()
    {
        var client = await factory.CreateSignedInClientAsync();
        var user = await client.GetFromJsonAsync<UserResponse>("/auth/me");
        await WrittenRowsAsync("/auth/me");
        Assert.Equal(1, await QueryAsync<int>("SELECT COUNT(*) FROM dbo.Requests WHERE UserId = @Id", new { user!.Id }));

        var request = new HttpRequestMessage(HttpMethod.Delete, "/auth/me") { Content = JsonContent.Create(new DeleteUserRequest("correct horse battery")) };
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(request)).StatusCode);
        Assert.Equal(0, await QueryAsync<int>("SELECT COUNT(*) FROM dbo.Requests WHERE UserId = @Id", new { user.Id }));

        // The request that deleted the user is still waiting: it is written without the user.
        Assert.Null((await WrittenRowsAsync("/auth/me")).Last().UserId);
    }

    [Fact]
    public async Task ExpiredSessions_AreDeleted()
    {
        await factory.CreateSignedInClientAsync();
        var active = await factory.CreateSignedInClientAsync();
        await QueryAsync<int>("UPDATE dbo.Sessions SET ExpiresAt = DATEADD(MINUTE, -1, SYSUTCDATETIME()) WHERE Id < (SELECT MAX(Id) FROM dbo.Sessions)");

        await RunStoreAsync<SessionStore>(store => store.DeleteExpiredAsync());

        Assert.Equal(1, await QueryAsync<int>("SELECT COUNT(*) FROM dbo.Sessions"));
        Assert.Equal(HttpStatusCode.OK, (await active.GetAsync("/auth/me")).StatusCode);
    }
}
