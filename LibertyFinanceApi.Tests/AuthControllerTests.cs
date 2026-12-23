using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Dapper;
using LibertyFinanceApi.Data;
using LibertyFinanceApi.Dtos;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace LibertyFinanceApi.Tests;

public sealed class AuthControllerTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Password = "correct horse battery";

    // Every test registers its own user, so tests sharing the database never collide.
    private static RegisterRequest NewUser()
    {
        var suffix = Guid.NewGuid().ToString("N")[..12];
        return new RegisterRequest("Test User", "user" + suffix + "@example.com", "user" + suffix, Password);
    }

    private async Task<(string SessionKey, RegisterRequest User)> RegisterAsync()
    {
        var user = NewUser();
        var response = await factory.CreateSecureClient().PostAsJsonAsync("/auth/register", user);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var answer = await response.Content.ReadFromJsonAsync<AuthResponse>();
        return (answer!.Token, user);
    }

    private async Task<string> LoginAsync(string login)
    {
        var response = await factory.CreateSecureClient().PostAsJsonAsync("/auth/login", new LoginRequest(login, Password));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AuthResponse>())!.Token;
    }

    private HttpClient ClientWithKey(string sessionKey)
    {
        var client = factory.CreateSecureClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", sessionKey);
        return client;
    }

    [Fact]
    public async Task Register_ReturnsSessionKeyThatSignsIn()
    {
        var (sessionKey, user) = await RegisterAsync();

        var me = await ClientWithKey(sessionKey).GetFromJsonAsync<UserResponse>("/auth/me");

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
    public async Task Sessions_StoreOnlyTheKeyHash()
    {
        var (sessionKey, user) = await RegisterAsync();

        await using var connection = new SqlConnection(factory.ConnectionString);
        var storedHashes = (await connection.QueryAsync<byte[]>(
            "SELECT s.TokenHash FROM dbo.Sessions s JOIN dbo.Users u ON u.Id = s.UserId WHERE u.Username = @Username",
            new { user.Username })).ToList();

        Assert.Single(storedHashes);
        Assert.Equal(SessionStore.Hash(sessionKey), storedHashes[0]);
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
            var sessionKey = await LoginAsync(login);
            Assert.Equal(HttpStatusCode.OK, (await ClientWithKey(sessionKey).GetAsync("/auth/me")).StatusCode);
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
    public async Task Me_WithoutKeyAnswers401()
    {
        var response = await factory.CreateSecureClient().GetAsync("/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Me_WithUnknownKeyAnswers401()
    {
        var response = await ClientWithKey(SessionStore.NewKey()).GetAsync("/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Me_WithExpiredKeyAnswers401()
    {
        var (sessionKey, _) = await RegisterAsync();
        await using (var connection = new SqlConnection(factory.ConnectionString))
            await connection.ExecuteAsync(
                "UPDATE dbo.Sessions SET ExpiresAt = DATEADD(MINUTE, -1, SYSUTCDATETIME()) WHERE TokenHash = @TokenHash",
                new { TokenHash = SessionStore.Hash(sessionKey) });

        var response = await ClientWithKey(sessionKey).GetAsync("/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Logout_EndsOnlyThatSession()
    {
        var (firstKey, user) = await RegisterAsync();
        var secondKey = await LoginAsync(user.Username!);

        var logout = await ClientWithKey(firstKey).PostAsync("/auth/logout", null);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await ClientWithKey(firstKey).GetAsync("/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ClientWithKey(secondKey).GetAsync("/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Logout_WithoutKeyStillAnswers204()
    {
        var response = await factory.CreateSecureClient().PostAsync("/auth/logout", null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private const string NewPassword = "another horse battery";

    [Fact]
    public async Task ChangePassword_ReplacesItAndEndsTheOtherSessions()
    {
        var (firstKey, user) = await RegisterAsync();
        var secondKey = await LoginAsync(user.Username!);

        var response = await ClientWithKey(firstKey).PutAsJsonAsync("/auth/password", new ChangePasswordRequest(Password, NewPassword));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, (await response.Content.ReadFromJsonAsync<EndedSessionsResponse>())!.EndedCount);
        Assert.Equal(HttpStatusCode.OK, (await ClientWithKey(firstKey).GetAsync("/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await ClientWithKey(secondKey).GetAsync("/auth/me")).StatusCode);
        var client = factory.CreateSecureClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/auth/login", new LoginRequest(user.Username, Password))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/auth/login", new LoginRequest(user.Username, NewPassword))).StatusCode);
    }

    [Theory]
    [InlineData("wrong password here", NewPassword, "currentPassword")]
    [InlineData(null, NewPassword, "currentPassword")]
    [InlineData(Password, "short", "newPassword")]
    [InlineData(Password, null, "newPassword")]
    public async Task ChangePassword_SaysWhichFieldIsWrong(string? currentPassword, string? newPassword, string field)
    {
        var (sessionKey, user) = await RegisterAsync();

        var response = await ClientWithKey(sessionKey).PutAsJsonAsync("/auth/password", new ChangePasswordRequest(currentPassword, newPassword));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("\"" + field + "\"", await response.Content.ReadAsStringAsync());
        await LoginAsync(user.Username!);
    }

    [Fact]
    public async Task WrongCurrentPassword_LocksAfterFiveFailuresAsALoginDoes()
    {
        var (sessionKey, _) = await RegisterAsync();
        var client = ClientWithKey(sessionKey);

        for (var attempt = 0; attempt < 5; attempt++)
            await client.PutAsJsonAsync("/auth/password", new ChangePasswordRequest("wrong password here", NewPassword));
        var withRightPassword = await client.PutAsJsonAsync("/auth/password", new ChangePasswordRequest(Password, NewPassword));

        Assert.Equal(HttpStatusCode.TooManyRequests, withRightPassword.StatusCode);
    }

    [Fact]
    public async Task ChangeDetails_NeedsThePasswordAndFreeNames()
    {
        var (sessionKey, user) = await RegisterAsync();
        var (_, other) = await RegisterAsync();
        var client = ClientWithKey(sessionKey);
        var changed = NewUser();

        var wrongPassword = await client.PutAsJsonAsync("/auth/me", new ChangeUserRequest("New Name", changed.Email, changed.Username, "wrong password here"));
        var takenUsername = await client.PutAsJsonAsync("/auth/me", new ChangeUserRequest("New Name", changed.Email, other.Username, Password));
        var invalidEmail = await client.PutAsJsonAsync("/auth/me", new ChangeUserRequest("New Name", "not-an-email", changed.Username, Password));
        Assert.Equal(HttpStatusCode.BadRequest, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, takenUsername.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalidEmail.StatusCode);
        Assert.Equal(user.Username, (await client.GetFromJsonAsync<UserResponse>("/auth/me"))!.Username);

        var response = await client.PutAsJsonAsync("/auth/me", new ChangeUserRequest("New Name", changed.Email, changed.Username, Password));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(changed.Username, (await client.GetFromJsonAsync<UserResponse>("/auth/me"))!.Username);
        await LoginAsync(changed.Email!);
    }

    [Fact]
    public async Task EndOtherSessions_KeepsThisOne()
    {
        var (firstKey, user) = await RegisterAsync();
        var secondKey = await LoginAsync(user.Username!);
        var (strangerKey, _) = await RegisterAsync();

        var response = await ClientWithKey(firstKey).DeleteAsync("/auth/sessions");

        Assert.Equal(1, (await response.Content.ReadFromJsonAsync<EndedSessionsResponse>())!.EndedCount);
        Assert.Equal(HttpStatusCode.OK, (await ClientWithKey(firstKey).GetAsync("/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await ClientWithKey(secondKey).GetAsync("/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ClientWithKey(strangerKey).GetAsync("/auth/me")).StatusCode);
    }

    [Fact]
    public async Task AccountChanges_NeedASession()
    {
        var client = factory.CreateSecureClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PutAsJsonAsync("/auth/password", new ChangePasswordRequest(Password, NewPassword))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.DeleteAsync("/auth/sessions")).StatusCode);
        var delete = new HttpRequestMessage(HttpMethod.Delete, "/auth/me") { Content = JsonContent.Create(new DeleteUserRequest(Password)) };
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(delete)).StatusCode);
    }

    [Fact]
    public async Task Cors_AllowsGitHubPagesToSendTheSessionKey()
    {
        var preflight = new HttpRequestMessage(HttpMethod.Options, "/auth/me");
        preflight.Headers.Add("Origin", "https://barretobit.github.io");
        preflight.Headers.Add("Access-Control-Request-Method", "GET");
        preflight.Headers.Add("Access-Control-Request-Headers", "authorization");

        var response = await factory.CreateSecureClient().SendAsync(preflight);

        Assert.Equal("https://barretobit.github.io", response.Headers.GetValues("Access-Control-Allow-Origin").Single());
        Assert.Contains("Authorization", response.Headers.GetValues("Access-Control-Allow-Headers").Single(), StringComparison.OrdinalIgnoreCase);
        // Browsers remember the answer instead of asking before every call.
        Assert.Equal("7200", response.Headers.GetValues("Access-Control-Max-Age").Single());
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
