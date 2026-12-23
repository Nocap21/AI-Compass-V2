using System.Net;
using System.Net.Sockets;

namespace AICompass.Api.Services.Acquisition;

public interface IDnsResolver
{
    Task<IPAddress[]> ResolveHostAddressesAsync(string host, CancellationToken cancellationToken);
}

public sealed class SystemDnsResolver : IDnsResolver
{
    public Task<IPAddress[]> ResolveHostAddressesAsync(string host, CancellationToken cancellationToken) =>
        Dns.GetHostAddressesAsync(host, cancellationToken);
}

public interface ISsrfAddressValidator
{
    bool IsPublicIpAddress(IPAddress address);

    Task<IReadOnlyList<IPAddress>> ResolveAndValidateHostAsync(string host, CancellationToken cancellationToken);
}

public sealed class SsrfAddressValidator(IDnsResolver dnsResolver) : ISsrfAddressValidator
{
    public bool IsPublicIpAddress(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return IsPublicIPv4(address);
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            return IsPublicIPv6(address);
        }

        return false;
    }

    public async Task<IReadOnlyList<IPAddress>> ResolveAndValidateHostAsync(string host, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            throw new SsrfBlockedException("Invalid host.");
        }

        if (IPAddress.TryParse(host, out var literalAddress))
        {
            if (!IsPublicIpAddress(literalAddress))
            {
                throw new SsrfBlockedException("Target network address is not permitted.");
            }

            return [literalAddress];
        }

        IPAddress[] addresses;
        try
        {
            addresses = await dnsResolver.ResolveHostAddressesAsync(host, cancellationToken);
        }
        catch (SocketException)
        {
            throw new SsrfBlockedException("Target host could not be resolved.");
        }

        if (addresses.Length == 0)
        {
            throw new SsrfBlockedException("Target host could not be resolved.");
        }

        foreach (var address in addresses)
        {
            if (!IsPublicIpAddress(address))
            {
                throw new SsrfBlockedException("Target network address is not permitted.");
            }
        }

        return addresses;
    }

    private static bool IsPublicIPv4(IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        if (bytes.Length != 4)
        {
            return false;
        }

        var b0 = bytes[0];
        var b1 = bytes[1];
        var b2 = bytes[2];

        // 0.0.0.0/8 ("This" network / unspecified)
        if (b0 == 0) return false;

        // 10.0.0.0/8 (RFC1918 private)
        if (b0 == 10) return false;

        // 100.64.0.0/10 (Carrier-grade NAT)
        if (b0 == 100 && b1 >= 64 && b1 <= 127) return false;

        // 127.0.0.0/8 (Loopback)
        if (b0 == 127) return false;

        // 169.254.0.0/16 (Link-local / Cloud metadata 169.254.169.254)
        if (b0 == 169 && b1 == 254) return false;

        // 172.16.0.0/12 (RFC1918 private)
        if (b0 == 172 && b1 >= 16 && b1 <= 31) return false;

        // 192.0.0.0/24 (IETF protocol assignments)
        if (b0 == 192 && b1 == 0 && b2 == 0) return false;

        // 192.0.2.0/24 (TEST-NET-1)
        if (b0 == 192 && b1 == 0 && b2 == 2) return false;

        // 192.168.0.0/16 (RFC1918 private)
        if (b0 == 192 && b1 == 168) return false;

        // 198.18.0.0/15 (Benchmarking)
        if (b0 == 198 && (b1 == 18 || b1 == 19)) return false;

        // 198.51.100.0/24 (TEST-NET-2)
        if (b0 == 198 && b1 == 51 && b2 == 100) return false;

        // 203.0.113.0/24 (TEST-NET-3)
        if (b0 == 203 && b1 == 0 && b2 == 113) return false;

        // 224.0.0.0/4 (Multicast) and 240.0.0.0/4 (Reserved / Broadcast)
        if (b0 >= 224) return false;

        return true;
    }

    private static bool IsPublicIPv6(IPAddress address)
    {
        if (IPAddress.IsLoopback(address) ||
            address.Equals(IPAddress.IPv6Any) ||
            address.Equals(IPAddress.IPv6None) ||
            address.IsIPv6LinkLocal ||
            address.IsIPv6Multicast ||
            address.IsIPv6SiteLocal ||
            address.IsIPv6Teredo)
        {
            return false;
        }

        var bytes = address.GetAddressBytes();
        if (bytes.Length != 16)
        {
            return false;
        }

        // fc00::/7 (Unique Local Addresses)
        if ((bytes[0] & 0xFE) == 0xFC) return false;

        // fe80::/10 (Link-local)
        if (bytes[0] == 0xFE && (bytes[1] & 0xC0) == 0x80) return false;

        // ff00::/8 (Multicast)
        if (bytes[0] == 0xFF) return false;

        // 2001:db8::/32 (Documentation)
        if (bytes[0] == 0x20 && bytes[1] == 0x01 && bytes[2] == 0x0D && bytes[3] == 0xB8) return false;

        // 2002::/16 (6to4 - disallow to prevent embedded private IPv4 tunneling)
        if (bytes[0] == 0x20 && bytes[1] == 0x02) return false;

        // 64:ff9b::/96 (NAT64)
        if (bytes[0] == 0x00 && bytes[1] == 0x64 && bytes[2] == 0xFF && bytes[3] == 0x9B) return false;

        return true;
    }
}

public sealed class SsrfBlockedException(string message) : Exception(message);
