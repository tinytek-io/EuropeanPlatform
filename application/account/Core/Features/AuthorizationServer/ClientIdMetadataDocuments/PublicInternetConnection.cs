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
        return new SocketsHttpHandler { AllowAutoRedirect = false, UseProxy = false, ConnectCallback = ConnectAsync };
    }

    public static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return !(IPAddress.IsLoopback(address)
                     || address.Equals(IPAddress.IPv6None)
                     || address.Equals(IPAddress.IPv6Any)
                     || address.IsIPv6LinkLocal
                     || address.IsIPv6SiteLocal
                     || address.IsIPv6UniqueLocal
                     || address.IsIPv6Multicast);
        }

        var bytes = address.GetAddressBytes();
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

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken);
        if (addresses.Length == 0 || !addresses.All(IsPublicAddress))
        {
            throw new HttpRequestException($"The host '{context.DnsEndPoint.Host}' does not resolve to public internet addresses only.");
        }

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses[0], context.DnsEndPoint.Port, cancellationToken);
            return new NetworkStream(socket, true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
