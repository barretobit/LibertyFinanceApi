using System.Net;
using LibertyFinanceApi.Data;
using LibertyFinanceApi.Monitoring;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

namespace LibertyFinanceApi.Tests;

/// <summary>Addresses and their locations, without database or internet.</summary>
public sealed class MonitoringTests
{
    private const string TwoNetworks =
        """
        [
          { "ip": "81.62.155.0", "country": "Switzerland", "country_code": "CH", "region": "Zurich", "city": "Zurich", "organization_name": "Swisscom", "latitude": "47" },
          { "ip": "2001:db8:1::", "country": "Portugal", "organization_name": "Example" }
        ]
        """;

    private sealed class FakeGeoJs(Func<HttpResponseMessage> answer) : HttpMessageHandler, IHttpClientFactory
    {
        public List<string> Asked { get; } = [];

        public HttpClient CreateClient(string name) => new(this, disposeHandler: false) { BaseAddress = new Uri("https://geo.test/") };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
        {
            Asked.Add(request.RequestUri!.ToString());
            return Task.FromResult(answer());
        }
    }

    private static HttpContext From(string? address) =>
        new DefaultHttpContext { Connection = { RemoteIpAddress = address is null ? null : IPAddress.Parse(address) } };

    private static IpLocator Locator(FakeGeoJs geoJs) => new(geoJs, new ConfigurationBuilder().Build(), NullLogger<IpLocator>.Instance);

    [Theory]
    [InlineData("81.62.155.23", "81.62.155.23")]
    [InlineData("::ffff:81.62.155.23", "81.62.155.23")]
    [InlineData("2001:db8:1:2:3:4:5:6", "2001:db8:1:2::")]
    [InlineData(null, "unknown")]
    public void Limits_CountPerAddress_AndPerNetworkForIpv6(string? address, string key) =>
        Assert.Equal(key, ClientAddress.RateLimitKey(From(address)));

    [Theory]
    [InlineData("81.62.155.23", "81.62.155.0")]
    [InlineData("2001:db8:1:2:3:4:5:6", "2001:db8:1::")]
    [InlineData("127.0.0.1", null)]
    [InlineData("::1", null)]
    [InlineData("unknown", null)]
    public void OnlyTheNetwork_IsLookedUp(string address, string? network) =>
        Assert.Equal(network, ClientAddress.LocationKey(address));

    [Fact]
    public async Task Locations_AreAskedForOncePerNetwork()
    {
        var geoJs = new FakeGeoJs(() => new HttpResponseMessage { Content = new StringContent(TwoNetworks) });
        var locator = Locator(geoJs);

        var locations = await locator.FindAsync(["81.62.155.23", "81.62.155.99", "2001:db8:1:2::5", "unknown"], default);
        var again = await locator.FindAsync(["81.62.155.7"], default);

        var zurich = new Location("Switzerland", "Zurich", "Zurich", "Swisscom");
        Assert.Equal(3, locations.Count);
        Assert.Equal(zurich, locations["81.62.155.23"]);
        Assert.Equal(zurich, locations["81.62.155.99"]);
        Assert.Equal(new Location("Portugal", null, null, "Example"), locations["2001:db8:1:2::5"]);
        Assert.Equal(zurich, again["81.62.155.7"]);
        Assert.Equal("https://geo.test/v1/ip/geo.json?ip=81.62.155.0,2001:db8:1::", Assert.Single(geoJs.Asked));
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, "")]
    [InlineData(HttpStatusCode.OK, "<html>Not JSON</html>")]
    public async Task Locations_StayEmpty_WhenTheyCannotBeLookedUp(HttpStatusCode status, string body)
    {
        var geoJs = new FakeGeoJs(() => new HttpResponseMessage(status) { Content = new StringContent(body) });

        Assert.Empty(await Locator(geoJs).FindAsync(["81.62.155.23"], default));
    }
}
