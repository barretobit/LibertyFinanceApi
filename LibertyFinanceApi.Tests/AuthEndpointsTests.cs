using System.Net;
using System.Net.Http.Json;
using Dapper;
using LibertyFinanceApi.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace LibertyFinanceApi.Tests;

public sealed class AuthEndpointsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Password = "correct horse battery";

    // Every test registers its own user, so tests sharing the database never collide.
    private static RegisterRequest NewUser()
    {
        var suffix = Guid.NewGuid().ToString("N")[..12];
        return new RegisterRequest("Test User", "user" + suffix + "@example.com", "user" + suffix, Password);
    }

    private async Task<(HttpClient Client, RegisterRequest User)> RegisterAsync()
    {
        var client = factory.CreateSecureClient();
        var user = NewUser();
        var response = await client.PostAsJsonAsync("/auth/register", user);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (client, user);
    }

    [Fact]
    public async Task Register_CreatesUserAndStartsSession()
    {
        var (client, user) = await RegisterAsync();

        var me = await client.GetFromJsonAsync<UserResponse>("/auth/me");

        Assert.NotNull(me);
        Assert.Equal(user.Username, me.Username);
        Assert.Equal(user.Email, me.Email);
        Assert.Equal("Test User", me.Name);
    }

    [Fact]
    public async Task Register_StoresHashNotPassword()
    {
        var (_, user) = await RegisterAsync();

        await using var connection = new SqlConnection(factory.ConnectionString);
        var storedHash = await connection.QuerySingleAsync<string>(
            "SELECT PasswordHash FROM dbo.Users WHERE Username = @Username", new { user.Username });

        Assert.DoesNotContain(Password, storedHash);
        // "AQAAAA" starts the ASP.NET Core Identity version 3 format: PBKDF2 with a salt.
        Assert.StartsWith("AQAAAA", storedHash);
    }

    [Fact]
    public async Task Register_RejectsTakenEmailInAnyCase()
    {
        var (_, user) = await RegisterAsync();
        var duplicate = NewUser() with { Email = user.Email!.ToUpperInvariant() };

        var response = await factory.CreateSecureClient().PostAsJsonAsync("/auth/register", duplicate);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("This email is already registered.", (await response.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);
    }

    [Fact]
    public async Task Register_RejectsTakenUsernameInAnyCase()
    {
        var (_, user) = await RegisterAsync();
        var duplicate = NewUser() with { Username = user.Username!.ToUpperInvariant() };

        var response = await factory.CreateSecureClient().PostAsJsonAsync("/auth/register", duplicate);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("This username is already taken.", (await response.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);
    }

    [Theory]
    [InlineData("", "a@example.com", "valid_name", Password)]
    [InlineData("Name", "not-an-email", "valid_name", Password)]
    [InlineData("Name", "b@example.com", "ab", Password)]
    [InlineData("Name", "c@example.com", "has@sign", Password)]
    [InlineData("Name", "d@example.com", "valid_name", "short")]
    public async Task Register_RejectsInvalidInput(string name, string email, string username, string password)
    {
        var response = await factory.CreateSecureClient()
            .PostAsJsonAsync("/auth/register", new RegisterRequest(name, email, username, password));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Login_WorksWithEmailOrUsernameInAnyCase()
    {
        var (_, user) = await RegisterAsync();

        foreach (var login in new[] { user.Email!, user.Username!, user.Username!.ToUpperInvariant() })
        {
            var client = factory.CreateSecureClient();
            var response = await client.PostAsJsonAsync("/auth/login", new LoginRequest(login, Password));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/auth/me")).StatusCode);
        }
    }

    [Fact]
    public async Task Login_GivesSameAnswerForWrongPasswordAndUnknownUser()
    {
        var (_, user) = await RegisterAsync();
        var client = factory.CreateSecureClient();

        var wrongPassword = await client.PostAsJsonAsync("/auth/login", new LoginRequest(user.Username, "wrong password here"));
        var unknownUser = await client.PostAsJsonAsync("/auth/login", new LoginRequest("nobody_" + Guid.NewGuid().ToString("N")[..8], Password));

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownUser.StatusCode);
        Assert.Equal(await wrongPassword.Content.ReadAsStringAsync(), await unknownUser.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Login_LocksAccountAfterFiveFailures()
    {
        var (_, user) = await RegisterAsync();
        var client = factory.CreateSecureClient();

        for (var attempt = 0; attempt < 5; attempt++)
            await client.PostAsJsonAsync("/auth/login", new LoginRequest(user.Username, "wrong password here"));
        var withCorrectPassword = await client.PostAsJsonAsync("/auth/login", new LoginRequest(user.Username, Password));

        Assert.Equal(HttpStatusCode.TooManyRequests, withCorrectPassword.StatusCode);
    }

    [Fact]
    public async Task Me_WithoutSessionAnswers401WithoutRedirect()
    {
        var response = await factory.CreateSecureClient().GetAsync("/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Logout_EndsSession()
    {
        var (client, _) = await RegisterAsync();

        var logout = await client.PostAsync("/auth/logout", null);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Login_IsRateLimitedPerClient()
    {
        using var limitedFactory = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["RateLimiting:AuthRequestsPerMinute"] = "2" })));
        var client = limitedFactory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        var request = new LoginRequest("nobody", Password);

        await client.PostAsJsonAsync("/auth/login", request);
        await client.PostAsJsonAsync("/auth/login", request);
        var third = await client.PostAsJsonAsync("/auth/login", request);

        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
    }
}
