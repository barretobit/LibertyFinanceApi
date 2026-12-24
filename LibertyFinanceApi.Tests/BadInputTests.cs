using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using Microsoft.Data.SqlClient;

namespace LibertyFinanceApi.Tests;

/// <summary>Whatever a request holds, the answer says what is wrong with it: never 500, and never more rows than there may be.</summary>
public sealed class BadInputTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Account =
        """
        { "portfolioId": PORTFOLIO, "name": "Savings", "type": "Cash Account", "currency": "CHF", "openingDate": "2026-01-01", "openingValue": 0,
          "trackPerformance": false, "valueOnly": false, "includeInNetWorth": true, "includeInLiquidNetWorth": true }
        """;

    // One right body per list. ACCOUNT and the others stand for ids of the test's profile.
    private static readonly Dictionary<string, string> RightBodies = new()
    {
        ["custodians"] = """{ "name": "Bank", "notes": "" }""",
        ["portfolios"] = """{ "name": "Growth", "description": "" }""",
        ["accounts"] = Account,
        ["transactions"] = """{ "accountId": ACCOUNT, "type": "deposit", "date": "2026-02-01", "amount": 1000, "quantity": 1, "unitPrice": 1, "fee": 1, "notes": "" }""",
        ["assets"] = """{ "accountId": ACCOUNT, "name": "Car", "currency": "CHF", "purchaseDate": "2020-05-01", "purchaseValue": 30000, "depreciationPercent": 10, "ownershipPercent": 100 }""",
        ["asset-history"] = """{ "assetId": ASSET, "kind": "value", "date": "2026-01-01", "amount": 18000 }""",
        ["incomes"] = """{ "month": "2026-01", "source": "Salary", "amount": 8000, "currency": "CHF", "notes": "" }""",
        ["expenses"] = """{ "year": 2026, "description": "Insurance", "amount": 1200, "currency": "CHF", "frequency": "yearly", "paymentMonth": 3, "notes": "" }""",
        ["debts"] = """{ "description": "Dinner", "person": "Ana", "direction": "owed", "amount": 50, "currency": "CHF", "date": "2026-01-10", "notes": "" }""",
        ["goals"] = """{ "name": "Emergency fund", "target": 20000, "priority": 1, "allocations": [{ "accountId": ACCOUNT, "sharePercent": 50 }] }""",
    };

    private static readonly string[] BadValues =
    [
        "null", "true", "\"\"", "\"x\"", "[]", "{}", "[null]", "-1", "0", "300", "99999", "2147483648", "1.23456789", "1e300",
        "999999999999999999999999999", "\"9999-12-31\"", "\"0001-01-01\"", "\"\\u0000\"", "\"'; DROP TABLE dbo.Users; --\"", "\"" + new string('x', 5000) + "\"",
    ];

    private static async Task<int> CreateAsync(HttpClient client, string path, string body)
    {
        var response = await PostAsync(client, path, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, string path, string body) =>
        client.PostAsync(path, new StringContent(body, Encoding.UTF8, "application/json"));

    /// <summary>A signed-in user's profile with a portfolio, an account and an asset. Fill puts their ids in a body.</summary>
    private async Task<(HttpClient Client, string ProfilePath, Func<string, string> Fill)> CreateProfileAsync()
    {
        var client = await factory.CreateSignedInClientAsync();
        var profilePath = "/profiles/" + await CreateAsync(client, "/profiles", """{ "name": "Personal", "mainCurrency": "CHF" }""");
        var portfolioId = await CreateAsync(client, profilePath + "/portfolios", RightBodies["portfolios"]);
        var accountId = await CreateAsync(client, profilePath + "/accounts", Account.Replace("PORTFOLIO", portfolioId.ToString()));
        var assetId = await CreateAsync(client, profilePath + "/assets", RightBodies["assets"].Replace("ACCOUNT", accountId.ToString()));
        return (client, profilePath, body => body
            .Replace("PORTFOLIO", portfolioId.ToString()).Replace("ACCOUNT", accountId.ToString()).Replace("ASSET", assetId.ToString()));
    }

    public static TheoryData<string> Lists => new(RightBodies.Keys);

    [Theory]
    [MemberData(nameof(Lists))]
    public async Task AnyValueInAnyField_NeverCrashes(string list)
    {
        var (client, profilePath, fill) = await CreateProfileAsync();
        var rightBody = fill(RightBodies[list]);
        var crashes = new List<string>();
        foreach (var field in JsonNode.Parse(rightBody)!.AsObject().Select(property => property.Key))
        {
            foreach (var value in BadValues)
            {
                var body = JsonNode.Parse(rightBody)!.AsObject();
                body[field] = JsonNode.Parse(value);
                var response = await PostAsync(client, profilePath + "/" + list, body.ToJsonString());
                if ((int)response.StatusCode >= 500) crashes.Add(field + " = " + value[..Math.Min(40, value.Length)] + ": " + (int)response.StatusCode);
            }
        }
        Assert.Empty(crashes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{ \"name\": ")]
    [InlineData("not json")]
    public async Task BrokenBodies_AreAnswered400(string body)
    {
        var client = await factory.CreateSignedInClientAsync();

        foreach (var path in new[] { "/profiles", "/auth/register", "/auth/login" })
            Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(client, path, body)).StatusCode);
    }

    [Theory]
    [InlineData("custodians", 1_000, "INSERT INTO dbo.Custodians (ProfileId, Name, Notes, CreatedAt, UpdatedAt) SELECT TOP (@rows) @profileId, 'Bank', '', SYSUTCDATETIME(), SYSUTCDATETIME()")]
    [InlineData("transactions", 20_000, "INSERT INTO dbo.Transactions (AccountId, Type, Date, Amount, Notes, CreatedAt, UpdatedAt) SELECT TOP (@rows) @accountId, 'deposit', '2026-01-01', 1, '', SYSUTCDATETIME(), SYSUTCDATETIME()")]
    public async Task AFullList_TakesNoMore_UntilSomethingIsDeleted(string list, int maximum, string insert)
    {
        var (client, profilePath, fill) = await CreateProfileAsync();
        await using var connection = new SqlConnection(factory.ConnectionString);
        await connection.ExecuteAsync(
            insert + " FROM sys.all_columns a CROSS JOIN sys.all_columns b",
            new { rows = maximum - 1, profileId = int.Parse(profilePath.Split('/').Last()), accountId = int.Parse(fill("ACCOUNT")) });

        var lastId = await CreateAsync(client, profilePath + "/" + list, fill(RightBodies[list]));
        var refused = await PostAsync(client, profilePath + "/" + list, fill(RightBodies[list]));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("full", await refused.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(profilePath + "/" + list + "/" + lastId)).StatusCode);
        await CreateAsync(client, profilePath + "/" + list, fill(RightBodies[list]));
    }

    [Fact]
    public async Task AUser_HasAtMostTenProfiles()
    {
        var client = await factory.CreateSignedInClientAsync();
        for (var number = 1; number <= 10; number++)
            await CreateAsync(client, "/profiles", $$"""{ "name": "Profile {{number}}", "mainCurrency": "CHF" }""");

        Assert.Equal(HttpStatusCode.Conflict, (await PostAsync(client, "/profiles", """{ "name": "One more", "mainCurrency": "CHF" }""")).StatusCode);
    }

    [Fact]
    public async Task GoalAllocations_MustNotBeEmptyOrEndless()
    {
        var (client, profilePath, fill) = await CreateProfileAsync();
        var tooMany = string.Join(',', Enumerable.Repeat("""{ "accountId": 1, "sharePercent": 1 }""", 101));

        foreach (var allocations in new[] { "null", tooMany })
        {
            var body = """{ "name": "Goal", "target": 1, "priority": 1, "allocations": [LIST] }""".Replace("LIST", allocations);
            Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(client, profilePath + "/goals", body)).StatusCode);
        }
    }
}
