using System.Net;
using System.Net.NetworkInformation;
using WakeDashboard.Core.Services;
using Xunit;

namespace WakeDashboard.Tests;

public sealed class NetworkInterfaceServiceTests
{
    [Theory]
    [InlineData("192.168.1.50", "255.255.255.0", "192.168.1.255")]
    [InlineData("10.0.5.12", "255.255.0.0", "10.0.255.255")]
    [InlineData("192.168.1.130", "255.255.255.128", "192.168.1.255")]
    [InlineData("192.168.1.10", "255.255.255.128", "192.168.1.127")]
    public void CalculateBroadcastAddress_ComputesDirectedSubnetBroadcast(string ip, string mask, string expected)
    {
        var result = NetworkInterfaceService.CalculateBroadcastAddress(
            IPAddress.Parse(ip),
            IPAddress.Parse(mask));

        Assert.Equal(IPAddress.Parse(expected), result);
    }

    [Theory]
    [InlineData("Tailscale", "Tailscale Tunnel", NetworkInterfaceType.Tunnel, true)]
    [InlineData("vEthernet (WSL)", "Hyper-V Virtual Ethernet Adapter", NetworkInterfaceType.Ethernet, true)]
    [InlineData("Ethernet", "Realtek PCIe GbE Family Controller", NetworkInterfaceType.Ethernet, false)]
    [InlineData("Wi-Fi", "Intel(R) Wi-Fi 6E AX211", NetworkInterfaceType.Wireless80211, false)]
    public void IsLikelyVirtualAdapter_DistinguishesPhysicalFromVirtual(
        string name,
        string description,
        NetworkInterfaceType type,
        bool expectedVirtual)
    {
        Assert.Equal(expectedVirtual, NetworkInterfaceService.IsLikelyVirtualAdapter(name, description, type));
    }
}
