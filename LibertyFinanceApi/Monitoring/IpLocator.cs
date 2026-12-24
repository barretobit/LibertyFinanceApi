using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;
using LibertyFinanceApi.Data;

namespace LibertyFinanceApi.Monitoring;

/// <summary>
/// Finds country, region, city and provider of IP addresses with GeoJS (geojs.io), which is free and
/// needs no key. Only the network leaves the API (81.62.155.0), never a visitor's whole address, and
/// each network is asked for once. Without an answer the location stays empty.
/// "RequestLog:Locations": false switches it off.
/// </summary>
public sealed class IpLocator(IHttpClientFactory clients, IConfiguration configuration, ILogger<IpLocator> logger)
{
    private const int NetworksPerCall = 50;
    private const int MostKnown = 10_000;
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private sealed record Answer(string Ip, string? Country, string? Region, string? City, string? OrganizationName);

    private readonly ConcurrentDictionary<string, Location> known = new();

    /// <summary>The locations by address. Addresses without one are left out.</summary>
    public async Task<IReadOnlyDictionary<string, Location>> FindAsync(IEnumerable<string> addresses, CancellationToken cancellation)
    {
        if (!configuration.GetValue("RequestLog:Locations", true)) return new Dictionary<string, Location>();

        var networks = addresses.Distinct()
            .Select(address => (Address: address, Network: ClientAddress.LocationKey(address)))
            .Where(entry => entry.Network is not null)
            .ToDictionary(entry => entry.Address, entry => entry.Network!);
        await LearnAsync(networks.Values.Distinct().Where(network => !known.ContainsKey(network)).ToList(), cancellation);

        return networks.Where(entry => known.ContainsKey(entry.Value)).ToDictionary(entry => entry.Key, entry => known[entry.Value]);
    }

    private async Task LearnAsync(IReadOnlyCollection<string> networks, CancellationToken cancellation)
    {
        if (known.Count > MostKnown) known.Clear();
        try
        {
            foreach (var part in networks.Chunk(NetworksPerCall))
            {
                var path = "v1/ip/geo.json?ip=" + string.Join(',', part);
                var answers = await clients.CreateClient(nameof(IpLocator)).GetFromJsonAsync<List<Answer>>(path, Json, cancellation) ?? [];
                foreach (var answer in answers)
                    if (IPAddress.TryParse(answer.Ip, out var network))
                        known[network.ToString()] = new Location(answer.Country, answer.Region, answer.City, answer.OrganizationName);
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or TaskCanceledException && !cancellation.IsCancellationRequested)
        {
            logger.LogWarning("The locations of {Count} networks could not be looked up: {Message}", networks.Count, exception.Message);
        }
    }
}
