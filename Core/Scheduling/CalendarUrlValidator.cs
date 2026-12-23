using System.Net;
using System.Net.Sockets;
using App.Core.Exceptions;

namespace App.Core.Scheduling;

public static class CalendarUrlValidator
{
    private static readonly string[] BlockedHostSuffixes =
    [
        ".local",
        ".localhost",
        ".internal",
        ".home.arpa",
    ];

    public static Uri ValidateSyntax(string rawUrl, bool allowPrivateNetwork = false)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            throw new DomainValidationException(
                "Calendar feed URL is required.",
                "Invalid calendar URL"
            );
        }

        if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var uri))
        {
            throw new DomainValidationException(
                "Calendar feed URL must be a valid absolute URL.",
                "Invalid calendar URL"
            );
        }

        if (
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
        )
        {
            throw new DomainValidationException(
                "Calendar feed URL must use http:// or https://.",
                "Invalid calendar URL scheme"
            );
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new DomainValidationException(
                "Calendar feed URL must not include embedded credentials.",
                "Invalid calendar URL"
            );
        }

        var host = uri.DnsSafeHost.Trim().TrimEnd('.').ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(host))
        {
            throw new DomainValidationException(
                "Calendar feed URL host is missing.",
                "Invalid calendar URL"
            );
        }

        if (!allowPrivateNetwork)
        {
            if (
                string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
                || BlockedHostSuffixes.Any(s =>
                    host.EndsWith(s, StringComparison.OrdinalIgnoreCase)
                )
            )
            {
                throw new DomainValidationException(
                    "Local or private hostnames are not permitted for calendar feeds.",
                    "Blocked calendar host"
                );
            }

            if (IPAddress.TryParse(host, out var ip) && IsBlockedIpAddress(ip))
            {
                throw new DomainValidationException(
                    "Private, loopback, or link-local IP addresses are not permitted for calendar feeds.",
                    "Blocked calendar IP"
                );
            }
        }

        return uri;
    }

    public static async Task<Uri> ValidateAndResolveAsync(
        string rawUrl,
        bool allowPrivateNetwork = false,
        CancellationToken cancellationToken = default
    )
    {
        var uri = ValidateSyntax(rawUrl, allowPrivateNetwork);
        if (allowPrivateNetwork || IPAddress.TryParse(uri.DnsSafeHost, out _))
        {
            return uri;
        }

        IPAddress[] addresses;
        try
        {
            addresses = await Dns.GetHostAddressesAsync(uri.DnsSafeHost, cancellationToken);
        }
        catch (SocketException ex)
        {
            throw new DomainValidationException(
                $"Could not resolve calendar host '{uri.DnsSafeHost}': {ex.Message}",
                "Unresolvable calendar host"
            );
        }

        if (addresses.Length == 0 || addresses.Any(IsBlockedIpAddress))
        {
            throw new DomainValidationException(
                "Calendar host resolves to a private, loopback, or link-local address.",
                "Blocked calendar IP"
            );
        }

        return uri;
    }

    public static bool IsBlockedIpAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (
            IPAddress.IsLoopback(address)
            || address.Equals(IPAddress.Any)
            || address.Equals(IPAddress.IPv6Any)
        )
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            // 0.0.0.0/8, 10.0.0.0/8, 127.0.0.0/8, 169.254.0.0/16, 172.16.0.0/12, 192.168.0.0/16, 100.64.0.0/10, 224.0.0.0/4+
            return bytes[0] == 0
                || bytes[0] == 10
                || bytes[0] == 127
                || (bytes[0] == 169 && bytes[1] == 254)
                || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                || (bytes[0] == 192 && bytes[1] == 168)
                || (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127)
                || bytes[0] >= 224;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.IsIPv6LinkLocal || address.IsIPv6Multicast || address.IsIPv6SiteLocal)
            {
                return true;
            }

            var bytes = address.GetAddressBytes();
            // fc00::/7 Unique local IPv6
            return (bytes[0] & 0xFE) == 0xFC;
        }

        return true;
    }

    public static string MaskUrl(string rawUrl)
    {
        if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var uri))
        {
            return "Invalid URL";
        }

        var path = uri.AbsolutePath;
        var previewPath =
            path.Length > 20 ? $"{path[..10]}...{path[^6..]}"
            : path.Length > 1 ? path
            : string.Empty;

        return $"{uri.Scheme}://{uri.Host}{previewPath}";
    }
}
