using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace LibertyFinanceApi.Tests;

public sealed class PreferencesControllerTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Preferences_AreSavedAndReturned()
    {
        var client = await factory.CreateSignedInClientAsync();
        Assert.Equal("{}", await client.GetStringAsync("/preferences"));

        var saved = await client.PutAsJsonAsync("/preferences", new { accentColor = "#c8a24a", metalUnit = "g" });
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);

        var preferences = await client.GetFromJsonAsync<JsonElement>("/preferences");
        Assert.Equal("#c8a24a", preferences.GetProperty("accentColor").GetString());

        var notAnObject = await client.PutAsJsonAsync("/preferences", new[] { 1, 2 });
        Assert.Equal(HttpStatusCode.BadRequest, notAnObject.StatusCode);
    }
}
