using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace WakeDashboard.Core.Services;

public sealed record AdapterEndpointInfo(
    string Id,
    string Name,
    string Description,
    IPAddress LocalIp,
    IPAddress SubnetMask,
    IPAddress BroadcastIp,
    bool IsLikelyPhysical);

public interface INetworkInterfaceService
{
    IReadOnlyList<AdapterEndpointInfo> GetActiveIPv4Adapters(bool includeVirtual = false);
}

public sealed class NetworkInterfaceService : INetworkInterfaceService
{
    private static readonly string[] VirtualKeywords =
    [
        "tailscale",
        "wireguard",
        "wintun",
        "hyper-v",
        "vethernet",
        "wsl",
        "virtualbox",
        "vmware",
        "vbox",
        "loopback",
        "bluetooth",
        "tap-windows",
        "zerotier",
        "nordlynx",
        "docker"
    ];

    public static IPAddress CalculateBroadcastAddress(IPAddress ipAddress, IPAddress subnetMask)
    {
        var ipBytes = ipAddress.GetAddressBytes();
        var maskBytes = subnetMask.GetAddressBytes();

        if (ipBytes.Length != 4 || maskBytes.Length != 4)
        {
            throw new ArgumentException("Only IPv4 addresses are supported for broadcast calculation.");
        }

        var broadcastBytes = new byte[4];
        for (var i = 0; i < 4; i++)
        {
            broadcastBytes[i] = (byte)(ipBytes[i] | (maskBytes[i] ^ 0xFF));
        }

        return new IPAddress(broadcastBytes);
    }

    public static bool IsLikelyVirtualAdapter(string name, string description, NetworkInterfaceType type)
    {
        if (type is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel)
        {
            return true;
        }

        var combined = $"{name} {description}".ToLowerInvariant();
        return VirtualKeywords.Any(keyword => combined.Contains(keyword, StringComparison.Ordinal));
    }

    public IReadOnlyList<AdapterEndpointInfo> GetActiveIPv4Adapters(bool includeVirtual = false)
    {
        var results = new List<AdapterEndpointInfo>();

        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up)
            {
                continue;
            }

            if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
            {
                continue;
            }

            var isPhysical = !IsLikelyVirtualAdapter(nic.Name, nic.Description, nic.NetworkInterfaceType);
            if (!includeVirtual && !isPhysical)
            {
                continue;
            }

            var ipProps = nic.GetIPProperties();
            foreach (var unicast in ipProps.UnicastAddresses)
            {
                if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                {
                    continue;
                }

                // Skip APIPA link-local addresses (169.254.x.x)
                var bytes = unicast.Address.GetAddressBytes();
                if (bytes[0] == 169 && bytes[1] == 254)
                {
                    continue;
                }

                var mask = unicast.IPv4Mask ?? IPAddress.Parse("255.255.255.0");
                // Skip /32 point-to-point tunnel addresses when finding LAN broadcast interfaces
                if (mask.Equals(IPAddress.Parse("255.255.255.255")) && !includeVirtual)
                {
                    continue;
                }

                var broadcast = CalculateBroadcastAddress(unicast.Address, mask);
                results.Add(new AdapterEndpointInfo(
                    nic.Id,
                    nic.Name,
                    nic.Description,
                    unicast.Address,
                    mask,
                    broadcast,
                    isPhysical));
            }
        }

        // Fallback: if strict filtering yielded nothing, allow virtual interfaces (excluding loopback)
        if (results.Count == 0 && !includeVirtual)
        {
            return GetActiveIPv4Adapters(includeVirtual: true);
        }

        return results;
    }
}
