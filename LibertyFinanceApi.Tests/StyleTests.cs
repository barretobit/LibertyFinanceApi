using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Dapper;
using LibertyFinanceApi.Dtos;
using Microsoft.Data.SqlClient;

namespace LibertyFinanceApi.Tests;

/// <summary>/style and /game/style: the same behaviour, but each with a table of its own.</summary>
public sealed class StyleTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string AccountStyle = """{"theme":"dark","accent":"#00e08a","numbers":"apostrophe","cards":["goals","summary"],"hiddenCards":[]}""";
    private const string GameStyle = """{"surface":"onyx","accent":"amber","font":"terminal"}""";

    public static TheoryData<string> Addresses => new("/style", "/game/style");

    private static Task<HttpResponseMessage> SaveAsync(HttpClient client, string address, string body) =>
        client.PutAsync(address, new StringContent(body, Encoding.UTF8, "application/json"));

    private async Task<int> CountAsync(string address, int userId)
    {
        await using var connection = new SqlConnection(factory.ConnectionString);
        var table = address == "/style" ? "dbo.Styles" : "game.Styles";
        return await connection.ExecuteScalarAsync<int>($"SELECT COUNT(*) FROM {table} WHERE UserId = @userId", new { userId });
    }

    private static async Task<int> UserIdAsync(HttpClient client) => (await client.GetFromJsonAsync<UserResponse>("/auth/me"))!.Id;

    [Theory]
    [MemberData(nameof(Addresses))]
    public async Task AStyle_IsSavedWhole_AndReplacedByTheNext(string address)
    {
        var client = await factory.CreateSignedInClientAsync();
        Assert.Equal("{}", await client.GetStringAsync(address));

        foreach (var style in new[] { AccountStyle, GameStyle, """{"name":"Zürich ✓ 日本 🏦"}""" })
        {
            Assert.Equal(HttpStatusCode.NoContent, (await SaveAsync(client, address, style)).StatusCode);

            var answer = await client.GetAsync(address);
            Assert.Equal("application/json", answer.Content.Headers.ContentType!.MediaType);
            Assert.Equal(style, await answer.Content.ReadAsStringAsync());
        }
        Assert.Equal(1, await CountAsync(address, await UserIdAsync(client)));
    }

    [Fact]
    public async Task AccountAndGame_KeepTheirOwn_AndSoDoesEveryUser()
    {
        var client = await factory.CreateSignedInClientAsync();
        var other = await factory.CreateSignedInClientAsync();

        await SaveAsync(client, "/style", AccountStyle);
        Assert.Equal("{}", await client.GetStringAsync("/game/style"));
        await SaveAsync(client, "/game/style", GameStyle);

        Assert.Equal(AccountStyle, await client.GetStringAsync("/style"));
        Assert.Equal(GameStyle, await client.GetStringAsync("/game/style"));
        // The choices of the old website are something else.
        Assert.Equal("{}", await client.GetStringAsync("/preferences"));
        Assert.Equal("{}", await other.GetStringAsync("/style"));
        Assert.Equal("{}", await other.GetStringAsync("/game/style"));
    }

    [Theory]
    [MemberData(nameof(Addresses))]
    public async Task WhatIsNoStyle_IsRefused_AndTheSavedOneStays(string address)
    {
        var client = await factory.CreateSignedInClientAsync();
        await SaveAsync(client, address, GameStyle);

        foreach (var body in new[] { "[1, 2]", "null", "\"dark\"", "5", StyleOf(4_001) })
        {
            var refused = await SaveAsync(client, address, body);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Equal("A style must be a JSON object of at most 4000 characters.", (await refused.Content.ReadFromJsonAsync<ErrorResponse>())!.Error);
        }
        foreach (var body in new[] { "", "{ \"theme\": ", "not json" })
            Assert.Equal(HttpStatusCode.BadRequest, (await SaveAsync(client, address, body)).StatusCode);

        Assert.Equal(GameStyle, await client.GetStringAsync(address));
        Assert.Equal(HttpStatusCode.NoContent, (await SaveAsync(client, address, StyleOf(4_000))).StatusCode);
    }

    /// <summary>A JSON object with this many characters.</summary>
    private static string StyleOf(int length) => """{"name":""}""".Insert(9, new string('é', length - 11));

    [Theory]
    [MemberData(nameof(Addresses))]
    public async Task TheFirstStyle_FromManyDevicesAtOnce_IsSavedOnce(string address)
    {
        var client = await factory.CreateSignedInClientAsync();

        var answers = await Task.WhenAll(Enumerable.Range(0, 12).Select(device => SaveAsync(client, address, JsonSerializer.Serialize(new { device }))));

        Assert.All(answers, answer => Assert.Equal(HttpStatusCode.NoContent, answer.StatusCode));
        Assert.Equal(1, await CountAsync(address, await UserIdAsync(client)));
    }

    [Fact]
    public async Task ADeletedUser_TakesBothStylesAlong()
    {
        var client = await factory.CreateSignedInClientAsync();
        var userId = await UserIdAsync(client);
        await SaveAsync(client, "/style", AccountStyle);
        await SaveAsync(client, "/game/style", GameStyle);
        Assert.Equal((1, 1), (await CountAsync("/style", userId), await CountAsync("/game/style", userId)));

        var request = new HttpRequestMessage(HttpMethod.Delete, "/auth/me") { Content = JsonContent.Create(new DeleteUserRequest("correct horse battery")) };
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(request)).StatusCode);

        Assert.Equal((0, 0), (await CountAsync("/style", userId), await CountAsync("/game/style", userId)));
    }
}
