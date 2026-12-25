using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Data.SqlClient;

namespace LibertyFinanceApi.Tests;

public sealed class ProfileDataControllersTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private sealed record Item(string Collection, int Id, object Body);

    private static async Task<JsonElement> PostAsync(HttpClient client, string path, object body)
    {
        var response = await client.PostAsJsonAsync(path, body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static int Id(JsonElement item) => item.GetProperty("id").GetInt32();

    private static async Task<string> CreateProfileAsync(HttpClient client) =>
        "/profiles/" + Id(await PostAsync(client, "/profiles", new { name = "Personal", mainCurrency = "CHF" }));

    private static object CashAccount(int portfolioId, int? custodianId = null, string? disabledOn = null, decimal openingValue = 40000) => new
    {
        portfolioId,
        custodianId,
        name = "Savings",
        type = "Cash Account",
        currency = "CHF",
        openingDate = "2026-01-01",
        openingValue,
        trackPerformance = false,
        valueOnly = false,
        includeInNetWorth = true,
        includeInLiquidNetWorth = true,
        disabledOn,
    };

    // One item of every kind in the profile, in the order they depend on each other.
    private static async Task<List<Item>> CreateOneOfEverythingAsync(HttpClient client, string profilePath)
    {
        var items = new List<Item>();
        async Task<int> AddAsync(string collection, object body)
        {
            var id = Id(await PostAsync(client, profilePath + "/" + collection, body));
            items.Add(new Item(collection, id, body));
            return id;
        }

        var custodianId = await AddAsync("custodians", new { name = "Bank" });
        var portfolioId = await AddAsync("portfolios", new { name = "Growth" });
        var accountId = await AddAsync("accounts", CashAccount(portfolioId, custodianId, openingValue: 0));
        await AddAsync("transactions", new { accountId, type = "deposit", date = "2026-02-01", amount = 1000 });
        var assetId = await AddAsync("assets", new
        {
            accountId,
            name = "Car",
            currency = "CHF",
            purchaseDate = "2020-05-01",
            purchaseValue = 30000,
            depreciationPercent = 10,
            ownershipPercent = 100,
        });
        await AddAsync("asset-history", new { assetId, kind = "value", date = "2026-01-01", amount = 18000 });
        await AddAsync("incomes", new { month = "2026-01", source = "Salary", amount = 8000, currency = "CHF" });
        await AddAsync("expenses", new { year = 2026, description = "Insurance", amount = 1200, currency = "CHF", frequency = "yearly", paymentMonth = 3 });
        await AddAsync("debts", new { description = "Dinner", person = "Ana", direction = "owed", amount = 50, currency = "CHF", date = "2026-01-10" });
        await AddAsync("goals", new
        {
            name = "Emergency fund",
            target = 20000,
            priority = 1,
            allocations = new[] { new { accountId, sharePercent = 50 } },
        });
        return items;
    }

    [Fact]
    public async Task Profile_CanBeCreatedListedUpdatedAndDeleted()
    {
        var client = await factory.CreateSignedInClientAsync();

        var created = await PostAsync(client, "/profiles", new { name = "Personal", mainCurrency = "CHF" });
        Assert.EndsWith("Z", created.GetProperty("createdAt").GetString());
        Assert.Equal(created.GetProperty("createdAt").GetString(), created.GetProperty("updatedAt").GetString());

        var update = await client.PutAsJsonAsync("/profiles/" + Id(created), new { name = "Family", mainCurrency = "EUR" });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        var profiles = await client.GetFromJsonAsync<JsonElement[]>("/profiles");
        Assert.Equal("Family", Assert.Single(profiles!).GetProperty("name").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/profiles/" + Id(created))).StatusCode);
        Assert.Empty((await client.GetFromJsonAsync<JsonElement[]>("/profiles"))!);
    }

    [Fact]
    public async Task Data_AnswersTheProfileWithTheSameListsAsEachCollection()
    {
        var client = await factory.CreateSignedInClientAsync();
        var profilePath = await CreateProfileAsync(client);
        var items = await CreateOneOfEverythingAsync(client, profilePath);
        // Another profile of the same user: its data must not show up.
        await CreateOneOfEverythingAsync(client, "/profiles/" + Id(await PostAsync(client, "/profiles", new { name = "Family", mainCurrency = "EUR" })));

        var names = items.Select(item => item.Collection).ToList();
        var answer = await client.GetFromJsonAsync<JsonElement>(profilePath + "/data?collections=" + string.Join(',', names));

        Assert.Equal("Personal", answer.GetProperty("profile").GetProperty("name").GetString());
        var collections = answer.GetProperty("collections");
        Assert.Equal(names, collections.EnumerateObject().Select(property => property.Name));
        foreach (var name in names)
            Assert.Equal(await client.GetStringAsync(profilePath + "/" + name), collections.GetProperty(name).GetRawText());
    }

    [Fact]
    public async Task Data_AnswersOnlyTheListsAskedFor()
    {
        var client = await factory.CreateSignedInClientAsync();
        var profilePath = await CreateProfileAsync(client);

        var some = await client.GetFromJsonAsync<JsonElement>(profilePath + "/data?collections=goals,accounts,goals");
        Assert.Equal(["goals", "accounts"], some.GetProperty("collections").EnumerateObject().Select(property => property.Name));

        var none = await client.GetFromJsonAsync<JsonElement>(profilePath + "/data");
        Assert.Empty(none.GetProperty("collections").EnumerateObject());

        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(profilePath + "/data?collections=accounts,users")).StatusCode);
    }

    [Fact]
    public async Task Data_OfAnotherUserOrWithoutSession_IsRefused()
    {
        var owner = await factory.CreateSignedInClientAsync();
        var path = await CreateProfileAsync(owner) + "/data?collections=accounts,transactions";

        var stranger = await factory.CreateSignedInClientAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateSecureClient().GetAsync(path)).StatusCode);
    }

    [Fact]
    public async Task Answers_AreCompressedWhenTheBrowserAcceptsIt()
    {
        var client = await factory.CreateSignedInClientAsync();
        var request = new HttpRequestMessage(HttpMethod.Get, await CreateProfileAsync(client) + "/data?collections=accounts");
        request.Headers.Add("Accept-Encoding", "gzip");

        var response = await client.SendAsync(request);

        Assert.Equal("gzip", Assert.Single(response.Content.Headers.ContentEncoding));
        await using var unzipped = new GZipStream(await response.Content.ReadAsStreamAsync(), CompressionMode.Decompress);
        var answer = await JsonSerializer.DeserializeAsync<JsonElement>(unzipped);
        Assert.Equal("Personal", answer.GetProperty("profile").GetProperty("name").GetString());
    }

    [Fact]
    public async Task EveryKindOfData_CanBeCreatedListedUpdatedAndDeleted()
    {
        var client = await factory.CreateSignedInClientAsync();
        var profilePath = await CreateProfileAsync(client);
        var items = await CreateOneOfEverythingAsync(client, profilePath);

        foreach (var item in items)
        {
            var path = profilePath + "/" + item.Collection;
            Assert.Equal(item.Id, Id(Assert.Single((await client.GetFromJsonAsync<JsonElement[]>(path))!)));
            Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(path + "/" + item.Id, item.Body)).StatusCode);
        }

        var account = (await client.GetFromJsonAsync<JsonElement[]>(profilePath + "/accounts"))![0];
        Assert.Equal("2026-01-01", account.GetProperty("openingDate").GetString());
        var goal = (await client.GetFromJsonAsync<JsonElement[]>(profilePath + "/goals"))![0];
        Assert.Equal(Id(account), goal.GetProperty("allocations")[0].GetProperty("accountId").GetInt32());

        foreach (var item in Enumerable.Reverse(items))
        {
            var path = profilePath + "/" + item.Collection;
            Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(path + "/" + item.Id)).StatusCode);
            Assert.Empty((await client.GetFromJsonAsync<JsonElement[]>(path))!);
        }
    }

    [Fact]
    public async Task DeletingProfile_DeletesEverythingInIt()
    {
        var client = await factory.CreateSignedInClientAsync();
        var rowsBefore = await CountProfileDataRowsAsync();
        var profilePath = await CreateProfileAsync(client);
        await CreateOneOfEverythingAsync(client, profilePath);

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(profilePath)).StatusCode);

        Assert.Equal(rowsBefore, await CountProfileDataRowsAsync());
    }

    [Fact]
    public async Task OtherUsers_CannotReachMyData()
    {
        var owner = await factory.CreateSignedInClientAsync();
        var ownerProfilePath = await CreateProfileAsync(owner);
        var portfolioId = Id(await PostAsync(owner, ownerProfilePath + "/portfolios", new { name = "Growth" }));
        var accountId = Id(await PostAsync(owner, ownerProfilePath + "/accounts", CashAccount(portfolioId)));

        var other = await factory.CreateSignedInClientAsync();
        var otherProfilePath = await CreateProfileAsync(other);

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync(ownerProfilePath + "/accounts")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync(ownerProfilePath)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.DeleteAsync(otherProfilePath + "/accounts/" + accountId)).StatusCode);
        var transaction = new { accountId, type = "deposit", date = "2026-02-01", amount = 1000 };
        Assert.Equal(HttpStatusCode.NotFound, (await other.PostAsJsonAsync(otherProfilePath + "/transactions", transaction)).StatusCode);

        Assert.Single((await owner.GetFromJsonAsync<JsonElement[]>(ownerProfilePath + "/accounts"))!);
    }

    [Fact]
    public async Task InvalidData_IsRefused()
    {
        var client = await factory.CreateSignedInClientAsync();
        var profilePath = await CreateProfileAsync(client);
        var portfolioId = Id(await PostAsync(client, profilePath + "/portfolios", new { name = "Growth" }));

        // A required field missing.
        var noCurrency = await client.PostAsJsonAsync(profilePath + "/accounts", new { portfolioId, name = "Savings", type = "Cash Account" });
        Assert.Equal(HttpStatusCode.BadRequest, noCurrency.StatusCode);

        // A rule of the database broken: a metal type on a cash account.
        var metalCash = await client.PostAsJsonAsync(profilePath + "/accounts", new
        {
            portfolioId, name = "Savings", type = "Cash Account", currency = "CHF", metalType = "Gold",
            openingDate = "2026-01-01", openingValue = 0,
            trackPerformance = false, valueOnly = false, includeInNetWorth = true, includeInLiquidNetWorth = true,
        });
        Assert.Equal(HttpStatusCode.BadRequest, metalCash.StatusCode);
        Assert.Contains("CK_Accounts_MetalOnlyForMetal", await metalCash.Content.ReadAsStringAsync());

        // A second profile with the same name.
        var duplicate = await client.PostAsJsonAsync("/profiles", new { name = "Personal", mainCurrency = "EUR" });
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

        // A new transaction on a disabled account.
        var disabledAccountId = Id(await PostAsync(client, profilePath + "/accounts", CashAccount(portfolioId, disabledOn: "2026-03-01")));
        var transaction = new { accountId = disabledAccountId, type = "deposit", date = "2026-04-01", amount = 100 };
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync(profilePath + "/transactions", transaction)).StatusCode);
    }

    private static object Account(int portfolioId, string type, bool? automaticValues, string? metalType = null, string? disabledOn = null) => new
    {
        portfolioId, name = "Account", type, currency = "CHF", metalType, openingDate = "2026-01-01", openingValue = 0,
        trackPerformance = true, valueOnly = false, automaticValues, includeInNetWorth = true, includeInLiquidNetWorth = true, disabledOn,
    };

    [Fact]
    public async Task AutomaticValues_FollowTheTypeAndTheChoice()
    {
        var client = await factory.CreateSignedInClientAsync();
        var profilePath = await CreateProfileAsync(client);
        var portfolioId = Id(await PostAsync(client, profilePath + "/portfolios", new { name = "Growth" }));
        async Task<JsonElement> AddAsync(string type, bool? automaticValues, string? metalType = null) =>
            await PostAsync(client, profilePath + "/accounts", Account(portfolioId, type, automaticValues, metalType));
        static bool IsAutomatic(JsonElement account) => account.GetProperty("automaticValues").GetBoolean();

        Assert.True(IsAutomatic(await AddAsync("Precious Metal", null, "Gold")));
        Assert.True(IsAutomatic(await AddAsync("Precious Metal", false, "Gold")));
        Assert.False(IsAutomatic(await AddAsync("Cash Account", true)));
        Assert.False(IsAutomatic(await AddAsync("Investment Account", null)));
        var shares = await AddAsync("Investment Account", true);
        Assert.True(IsAutomatic(shares));

        // A page from before automatic values does not send the field: the choice stays.
        async Task<JsonElement> UpdateAsync(bool? automaticValues) =>
            await (await client.PutAsJsonAsync(profilePath + "/accounts/" + Id(shares), Account(portfolioId, "Investment Account", automaticValues)))
                .Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(IsAutomatic(await UpdateAsync(null)));
        Assert.False(IsAutomatic(await UpdateAsync(false)));
        Assert.True(IsAutomatic(await UpdateAsync(true)));

        // Its value cannot be typed; shares can be bought.
        var valuation = await client.PostAsJsonAsync(profilePath + "/transactions", new { accountId = Id(shares), type = "valuation", date = "2026-02-01", amount = 1000 });
        Assert.Equal(HttpStatusCode.BadRequest, valuation.StatusCode);
        Assert.Contains("buys and sells only", await valuation.Content.ReadAsStringAsync());
        await PostAsync(client, profilePath + "/transactions", new { accountId = Id(shares), type = "buy", date = "2026-02-01", amount = 1000, symbol = "NESN.SW", quantity = 10, unitPrice = 100 });
    }

    // A profile with one investment account; answers the path of its transactions and the account's id.
    private static async Task<(string TransactionsPath, string AccountPath, int PortfolioId, int AccountId)> CreateInvestmentAccountAsync(HttpClient client, bool automaticValues)
    {
        var profilePath = await CreateProfileAsync(client);
        var portfolioId = Id(await PostAsync(client, profilePath + "/portfolios", new { name = "Growth" }));
        var accountId = Id(await PostAsync(client, profilePath + "/accounts", Account(portfolioId, "Investment Account", automaticValues)));
        return (profilePath + "/transactions", profilePath + "/accounts/" + accountId, portfolioId, accountId);
    }

    [Theory]
    [InlineData("buy", 10, 100, 1005.5, 5.5)]
    [InlineData("sell", 10, 100, -990, 10)]
    [InlineData("buy", 10, 100, 1000, 0)]
    [InlineData("buy", 3, 33.3333, 100, 0)] // a rounding of the bank is no fee
    [InlineData("buy", 7, 142.86, 1000, 0)] // the printed price is rounded up
    public async Task ShareTrade_FeeComesFromTheTotal(string type, decimal quantity, decimal unitPrice, decimal amount, decimal expectedFee)
    {
        var client = await factory.CreateSignedInClientAsync();
        var (path, _, _, accountId) = await CreateInvestmentAccountAsync(client, automaticValues: true);

        // Long before the account was added, in small letters, and with a fee that is not right.
        var trade = await PostAsync(client, path, new { accountId, type, date = "2019-05-02", amount, symbol = " nesn.sw ", quantity, unitPrice, fee = 77 });

        Assert.Equal("NESN.SW", trade.GetProperty("symbol").GetString());
        Assert.Equal(amount, trade.GetProperty("amount").GetDecimal());
        Assert.Equal(expectedFee, trade.GetProperty("fee").GetDecimal());

        // Changed later: worked out again.
        var changed = await client.PutAsJsonAsync(path + "/" + Id(trade), new { accountId, type = "buy", date = "2019-05-02", amount = 212, symbol = "NESN.SW", quantity = 2, unitPrice = 100 });
        Assert.Equal(12, (await changed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("fee").GetDecimal());
    }

    [Fact]
    public async Task ShareTrade_ThatCannotBeRight_IsRefused()
    {
        var client = await factory.CreateSignedInClientAsync();
        var (path, _, _, accountId) = await CreateInvestmentAccountAsync(client, automaticValues: true);
        async Task AssertRefusedAsync(string expected, string type, decimal amount, string? symbol = "AAPL", decimal? quantity = 10, decimal? unitPrice = 100)
        {
            var response = await client.PostAsJsonAsync(path, new { accountId, type, date = "2026-02-01", amount, symbol, quantity, unitPrice });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains(expected, await response.Content.ReadAsStringAsync());
        }

        await AssertRefusedAsync("symbol", "buy", 1000, symbol: null);
        await AssertRefusedAsync("symbol", "buy", 1000, symbol: "  ");
        await AssertRefusedAsync("less than the shares cost", "buy", 900);
        await AssertRefusedAsync("more than the shares brought", "sell", -1100);
        await AssertRefusedAsync("above 0", "buy", -1000);
        await AssertRefusedAsync("above 0", "sell", 1000);
        await AssertRefusedAsync("CK_Transactions_Trade", "buy", 1000, quantity: null);
        await AssertRefusedAsync("CK_Transactions_Trade", "buy", 1000, unitPrice: 0);
        await AssertRefusedAsync("too large", "buy", 1000, quantity: 1e27m, unitPrice: 1e27m);
        Assert.Empty((await client.GetFromJsonAsync<JsonElement[]>(path))!);
    }

    [Fact]
    public async Task AccountWithSharesOnly_CannotGetAValueByAChangeEither()
    {
        var client = await factory.CreateSignedInClientAsync();
        var (path, accountPath, portfolioId, accountId) = await CreateInvestmentAccountAsync(client, automaticValues: false);
        object Entry(string type, decimal amount) => new { accountId, type, date = "2026-02-01", amount };
        var deposit = Id(await PostAsync(client, path, Entry("deposit", 1000)));
        // An account whose value the user updates takes a trade as it is sent.
        var manualTrade = await PostAsync(client, path, new { accountId, type = "buy", date = "2026-02-02", amount = 900, symbol = "AAPL", quantity = 10, unitPrice = 100, fee = 3 });
        Assert.Equal(3, manualTrade.GetProperty("fee").GetDecimal());

        await client.PutAsJsonAsync(accountPath, Account(portfolioId, "Investment Account", true));

        // What was entered before stays, and can be put right.
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsJsonAsync(path + "/" + deposit, Entry("deposit", 1100))).StatusCode);
        // A trade cannot become a value.
        var response = await client.PutAsJsonAsync(path + "/" + Id(manualTrade), Entry("valuation", 5000));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("buys and sells only", await response.Content.ReadAsStringAsync());
        // One that is not there is still not found.
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync(path + "/0", new { accountId, type = "buy", date = "2026-02-02", amount = 100, symbol = "AAPL", quantity = 1, unitPrice = 100 })).StatusCode);
    }

    [Fact]
    public async Task AccountWithHistory_IsClosedAndOpenedAgainNotDeleted()
    {
        var client = await factory.CreateSignedInClientAsync();
        var profilePath = await CreateProfileAsync(client);
        var portfolioPath = profilePath + "/portfolios/" + Id(await PostAsync(client, profilePath + "/portfolios", new { name = "Growth" }));
        var portfolioId = int.Parse(portfolioPath.Split('/')[^1]);
        var accountId = Id(await PostAsync(client, profilePath + "/accounts", Account(portfolioId, "Investment Account", false)));
        var accountPath = profilePath + "/accounts/" + accountId;
        await PostAsync(client, profilePath + "/transactions", new { accountId, type = "deposit", date = "2026-02-01", amount = 1000 });

        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync(accountPath)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync(portfolioPath)).StatusCode);

        var closed = await client.PutAsJsonAsync(accountPath, Account(portfolioId, "Investment Account", false, disabledOn: "2026-03-01"));
        Assert.Equal("2026-03-01", (await closed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("disabledOn").GetString());
        var opened = await client.PutAsJsonAsync(accountPath, Account(portfolioId, "Investment Account", false));
        Assert.Equal(JsonValueKind.Null, (await opened.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("disabledOn").ValueKind);
        Assert.Single((await client.GetFromJsonAsync<JsonElement[]>(profilePath + "/transactions"))!);

        // One that never held anything was a mistake: it can go, and then its portfolio too.
        var emptyId = Id(await PostAsync(client, profilePath + "/portfolios", new { name = "Empty" }));
        var mistakeId = Id(await PostAsync(client, profilePath + "/accounts", Account(emptyId, "Cash Account", null)));
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(profilePath + "/accounts/" + mistakeId)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(profilePath + "/portfolios/" + emptyId)).StatusCode);
    }

    [Fact]
    public async Task DeletingUser_DeletesEverythingOfTheirsAndNothingElse()
    {
        // Somebody else, with data of the same kinds: all of it must stay.
        var neighbor = await factory.CreateSignedInClientAsync();
        var neighborPath = await CreateProfileAsync(neighbor);
        await CreateOneOfEverythingAsync(neighbor, neighborPath);
        await neighbor.GetAsync("/profiles/0/accounts");
        var neighborData = await neighbor.GetStringAsync(neighborPath + "/data?collections=custodians,portfolios,accounts,transactions,assets,asset-history,incomes,expenses,debts,goals");
        var rowsBefore = await CountAllRowsAsync();

        var client = await factory.CreateSignedInClientAsync();
        await CreateOneOfEverythingAsync(client, await CreateProfileAsync(client));
        await CreateOneOfEverythingAsync(client, "/profiles/" + Id(await PostAsync(client, "/profiles", new { name = "Family", mainCurrency = "EUR" })));
        await client.PutAsJsonAsync("/preferences", new { currency = "CHF" });

        // Without the right password nothing goes; the refusals are logged with the user's id.
        Assert.Equal(HttpStatusCode.BadRequest, (await DeleteUserAsync(client, "wrong password here")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await DeleteUserAsync(client, null)).StatusCode);
        Assert.Equal(2, (await client.GetFromJsonAsync<JsonElement[]>("/profiles"))!.Length);

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteUserAsync(client, "correct horse battery")).StatusCode);

        Assert.Equal(rowsBefore, await CountAllRowsAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/profiles")).StatusCode);
        Assert.Equal(neighborData, await neighbor.GetStringAsync(neighborPath + "/data?collections=custodians,portfolios,accounts,transactions,assets,asset-history,incomes,expenses,debts,goals"));
    }

    private static Task<HttpResponseMessage> DeleteUserAsync(HttpClient client, string? currentPassword) =>
        client.SendAsync(new HttpRequestMessage(HttpMethod.Delete, "/auth/me") { Content = JsonContent.Create(new { currentPassword }) });

    [Fact]
    public async Task OnceExpense_IsPaidInItsMonth()
    {
        var client = await factory.CreateSignedInClientAsync();
        var expensesPath = await CreateProfileAsync(client) + "/expenses";
        object Expense(string frequency, int? paymentMonth) =>
            new { year = 2026, description = "New laptop", amount = 1800, currency = "CHF", frequency, paymentMonth };

        var created = await PostAsync(client, expensesPath, Expense("once", 9));
        Assert.Equal("once", created.GetProperty("frequency").GetString());
        Assert.Equal(9, created.GetProperty("paymentMonth").GetInt32());
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync(expensesPath, Expense("yearly", null))).StatusCode);

        // A one-off expense needs its month; a monthly one has none.
        var onceWithoutMonth = await client.PostAsJsonAsync(expensesPath, Expense("once", null));
        Assert.Equal(HttpStatusCode.BadRequest, onceWithoutMonth.StatusCode);
        Assert.Contains("CK_Expenses_PaymentMonthByFrequency", await onceWithoutMonth.Content.ReadAsStringAsync());
        var monthlyWithMonth = await client.PostAsJsonAsync(expensesPath, Expense("monthly", 3));
        Assert.Equal(HttpStatusCode.BadRequest, monthlyWithMonth.StatusCode);
        Assert.Contains("CK_Expenses_PaymentMonthByFrequency", await monthlyWithMonth.Content.ReadAsStringAsync());

        var weekly = await client.PostAsJsonAsync(expensesPath, Expense("weekly", null));
        Assert.Equal(HttpStatusCode.BadRequest, weekly.StatusCode);
        Assert.Contains("CK_Expenses_Frequency", await weekly.Content.ReadAsStringAsync());
    }

    // Of every table there is, so a table added later is counted too.
    private async Task<string> CountAllRowsAsync()
    {
        await using var connection = new SqlConnection(factory.ConnectionString);
        var tables = (await connection.QueryAsync<string>("SELECT CONCAT(SCHEMA_NAME(schema_id), '.', name) FROM sys.tables ORDER BY name")).ToList();
        var counts = await connection.QueryAsync<string>(string.Join(" UNION ALL ", tables.Select(table => $"SELECT CONCAT('{table} ', COUNT(*)) FROM {table}")));
        return string.Join(", ", counts);
    }

    private async Task<int> CountProfileDataRowsAsync()
    {
        await using var connection = new SqlConnection(factory.ConnectionString);
        return await connection.ExecuteScalarAsync<int>(
            """
            SELECT (SELECT COUNT(*) FROM dbo.Profiles) + (SELECT COUNT(*) FROM dbo.Custodians) + (SELECT COUNT(*) FROM dbo.Portfolios)
                 + (SELECT COUNT(*) FROM dbo.Accounts) + (SELECT COUNT(*) FROM dbo.Transactions) + (SELECT COUNT(*) FROM dbo.Assets)
                 + (SELECT COUNT(*) FROM dbo.AssetHistory) + (SELECT COUNT(*) FROM dbo.Incomes) + (SELECT COUNT(*) FROM dbo.Expenses)
                 + (SELECT COUNT(*) FROM dbo.Debts) + (SELECT COUNT(*) FROM dbo.Goals) + (SELECT COUNT(*) FROM dbo.GoalAllocations)
            """);
    }
}
