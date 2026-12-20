using System.Net;
using System.Net.Sockets;

namespace Account.Features.AuthorizationServer.ClientIdMetadataDocuments;

/// <summary>
///     Connections for fetching a URL that an unauthenticated caller chose (a client's metadata document), so the fetch
///     cannot be turned against the cluster: the host is resolved here and every address must be on the public
///     internet, the connection goes to the address that was checked (a second DNS answer cannot swap it), and
///     redirects and proxies are off.
/// </summary>
public static class PublicInternetConnection
{
    public static SocketsHttpHandler CreateHandler()
    {
        return new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5), ConnectCallback = ConnectAsync };
    }

    public static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();

        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return !(address.IsIPv6LinkLocal
                     || address.IsIPv6SiteLocal
                     || address.IsIPv6UniqueLocal
                     || address.IsIPv6Multicast
                     || address.IsIPv6Teredo
                     || CarriesAnotherAddress(bytes));
        }

        return bytes[0] switch
        {
            0 or 10 or 127 => false, // "This network", private, loopback
            100 => bytes[1] is < 64 or > 127, // Carrier-grade NAT (100.64.0.0/10)
            169 => bytes[1] != 254, // Link-local, where cloud metadata services live
            172 => bytes[1] is < 16 or > 31, // Private
            192 => !(bytes[1] == 168 || (bytes[1] == 0 && bytes[2] == 0)), // Private, and IETF protocol assignments
            198 => bytes[1] is not (18 or 19), // Benchmarking
            >= 224 => false, // Multicast and reserved
            _ => true
        };
    }

    /// <summary>
    ///     IPv6 ranges whose addresses stand for an IPv4 address that a gateway may translate them to, so one of them
    ///     could reach an internal IPv4 address: NAT64 (64:ff9b::/96 and 64:ff9b:1::/48), 6to4 (2002::/16), and
    ///     everything under ::/96 (IPv4-compatible addresses, with the unspecified and loopback addresses).
    /// </summary>
    private static bool CarriesAnotherAddress(byte[] bytes)
    {
        var isNat64 = bytes[0] == 0x00 && bytes[1] == 0x64 && bytes[2] == 0xff && bytes[3] == 0x9b;
        var is6To4 = bytes[0] == 0x20 && bytes[1] == 0x02;
        return isNat64 || is6To4 || bytes[..12].All(value => value == 0);
    }

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken);
        if (addresses.Length == 0 || !addresses.All(IsPublicAddress))
        {
            throw new HttpRequestException($"The host '{context.DnsEndPoint.Host}' does not resolve to public internet addresses only.");
        }

        // Every address passed the check, so each is tried in turn: a host with an IPv6 and an IPv4 address is
        // still reachable from a network that only routes one of them.
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, cancellationToken);
            return new NetworkStream(socket, true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
