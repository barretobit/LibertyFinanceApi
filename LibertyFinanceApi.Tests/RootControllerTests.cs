using System.Net.Http.Json;
using System.Text.Json;

namespace LibertyFinanceApi.Tests;

public sealed class RootControllerTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Root_ShowsVersionAndCommit()
    {
        var root = await factory.CreateSecureClient().GetFromJsonAsync<JsonElement>("/");

        Assert.Equal("ok", root.GetProperty("status").GetString());
        Assert.Matches(@"^\d+\.\d+\.\d+$", root.GetProperty("version").GetString());
        // Tests always build inside the git checkout, so the commit is known.
        Assert.Matches("^[0-9a-f]{7}$", root.GetProperty("commit").GetString());
    }
}
