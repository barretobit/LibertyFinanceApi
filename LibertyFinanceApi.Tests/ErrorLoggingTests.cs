using System.Net;
using System.Net.Http.Json;
using Dapper;
using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace LibertyFinanceApi.Tests;

public sealed class ErrorLoggingTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private sealed record LogRow(bool IsMachine, int? StatusCode, string? Method, string? Path, int? UserId, string Message, string? StackTrace);

    private async Task<LogRow> LastLogAsync()
    {
        await using var connection = new SqlConnection(factory.ConnectionString);
        return await connection.QuerySingleAsync<LogRow>(
            "SELECT TOP 1 IsMachine, StatusCode, Method, Path, UserId, Message, StackTrace FROM dbo.Logs ORDER BY Id DESC");
    }

    [Fact]
    public async Task UserError_IsLoggedWithTheAnswerButNotTheRequestBody()
    {
        const string wrongPassword = "this is not the password";
        var response = await factory.CreateSecureClient().PostAsJsonAsync("/auth/login", new LoginRequest("nobody", wrongPassword));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        var log = await LastLogAsync();
        Assert.False(log.IsMachine);
        Assert.Equal(401, log.StatusCode);
        Assert.Equal("POST", log.Method);
        Assert.Equal("/auth/login", log.Path);
        Assert.Contains("Invalid login or password.", log.Message);
        Assert.DoesNotContain(wrongPassword, log.Message);
        Assert.Null(log.StackTrace);
    }

    [Fact]
    public async Task Crash_IsAnswered500AndLoggedAsSystemErrorWithStackTrace()
    {
        var signedInClient = await factory.CreateSignedInClientAsync();
        // The same API, but /profiles fails: its store cannot be built.
        await using var brokenFactory = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddScoped<ProfileStore>(_ => throw new InvalidOperationException("Test crash."))));
        var client = brokenFactory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = signedInClient.DefaultRequestHeaders.Authorization;

        var response = await client.GetAsync("/profiles");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("Unexpected error.", (await response.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);
        var log = await LastLogAsync();
        Assert.True(log.IsMachine);
        Assert.Equal(500, log.StatusCode);
        Assert.Equal("/profiles", log.Path);
        Assert.NotNull(log.UserId);
        Assert.Equal("InvalidOperationException: Test crash.", log.Message);
        Assert.StartsWith("System.InvalidOperationException: Test crash.", log.StackTrace);
        Assert.Contains(" at ", log.StackTrace);
    }
}
