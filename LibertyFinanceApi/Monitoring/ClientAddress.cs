using System.Net;
using System.Net.Sockets;

namespace LibertyFinanceApi.Monitoring;

/// <summary>The IP address a request came from, and the network it belongs to.</summary>
public static class ClientAddress
{
    public const string Unknown = "unknown";

    public static string Of(HttpContext context) => Find(context)?.ToString() ?? Unknown;

    /// <summary>
    /// Who a limit counts for. One IPv6 connection owns a whole /64 network and could take a new
    /// address for every request, so there the network counts.
    /// </summary>
    public static string RateLimitKey(HttpContext context) =>
        Find(context) is { } address ? Network(address, ipv4Bytes: 4, ipv6Bytes: 8).ToString() : Unknown;

    /// <summary>
    /// The network of an address, enough to tell the city: 81.62.155.0 for 81.62.155.23. Null for an
    /// address that is unknown or of this computer.
    /// </summary>
    public static string? LocationKey(string address) =>
        IPAddress.TryParse(address, out var parsed) && !IPAddress.IsLoopback(parsed) ? Network(parsed, ipv4Bytes: 3, ipv6Bytes: 6).ToString() : null;

    private static IPAddress? Find(HttpContext context) =>
        context.Connection.RemoteIpAddress is { IsIPv4MappedToIPv6: true } mapped ? mapped.MapToIPv4() : context.Connection.RemoteIpAddress;

    /// <summary>Keeps the first bytes of the address and sets the others to zero.</summary>
    private static IPAddress Network(IPAddress address, int ipv4Bytes, int ipv6Bytes)
    {
        var bytes = address.GetAddressBytes();
        bytes.AsSpan(address.AddressFamily is AddressFamily.InterNetwork ? ipv4Bytes : ipv6Bytes).Clear();
        return new IPAddress(bytes);
    }
}
