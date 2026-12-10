using System.Net;
using WakeDashboard.Core.Models;
using WakeDashboard.Core.Services;
using Xunit;

namespace WakeDashboard.Tests;

public sealed class WolSenderAndOrchestratorTests
{
    private sealed class FakeNetworkInterfaceService(IReadOnlyList<AdapterEndpointInfo> adapters) : INetworkInterfaceService
    {
        public IReadOnlyList<AdapterEndpointInfo> GetActiveIPv4Adapters(bool includeVirtual = false) => adapters;
    }

    private sealed class RecordingTransport : IWolTransport
    {
        public List<(IPAddress LocalIp, IPEndPoint Destination, byte[] Payload)> Sent { get; } = [];

        public Task SendPacketAsync(IPAddress localIp, IPEndPoint destination, byte[] payload, CancellationToken cancellationToken)
        {
            Sent.Add((localIp, destination, payload));
            return Task.CompletedTask;
        }
    }

    private sealed class SequencedProbeService(Queue<ProbeSnapshot> responses) : IHostProbeService
    {
        public int CallCount { get; private set; }

        public Task<ProbeSnapshot> ProbeAsync(TargetDeviceConfig config, CancellationToken cancellationToken = default)
        {
            CallCount++;
            var next = responses.Count > 1 ? responses.Dequeue() : responses.Peek();
            return Task.FromResult(next);
        }
    }

    [Fact]
    public async Task SendMagicPacketBurst_SendsAcrossAllAdaptersSubnetAndGlobalBroadcastsOnPorts9And7()
    {
        var adapter = new AdapterEndpointInfo(
            "eth0",
            "Ethernet",
            "Realtek PCIe",
            IPAddress.Parse("192.168.1.10"),
            IPAddress.Parse("255.255.255.0"),
            IPAddress.Parse("192.168.1.255"),
            true);

        var transport = new RecordingTransport();
        var sender = new WolSenderService(
            new FakeNetworkInterfaceService([adapter]),
            transport,
            packetsPerBurst: 2,
            intraBurstDelay: TimeSpan.Zero);

        var config = new TargetDeviceConfig
        {
            MacAddress = "AA-BB-CC-DD-EE-FF",
            Hostname = "windows-pc"
        };

        var sentCount = await sender.SendMagicPacketBurstAsync(config);

        // 2 burst packets * (subnet broadcast + 255.255.255.255) * (port 9 + port 7) = 8 packets
        Assert.Equal(8, sentCount);
        Assert.Equal(8, transport.Sent.Count);
        Assert.Contains(transport.Sent, s => s.Destination.Equals(new IPEndPoint(IPAddress.Parse("192.168.1.255"), 9)));
        Assert.Contains(transport.Sent, s => s.Destination.Equals(new IPEndPoint(IPAddress.Parse("192.168.1.255"), 7)));
        Assert.Contains(transport.Sent, s => s.Destination.Equals(new IPEndPoint(IPAddress.Broadcast, 9)));
        Assert.Contains(transport.Sent, s => s.Destination.Equals(new IPEndPoint(IPAddress.Broadcast, 7)));
        Assert.All(transport.Sent, s => Assert.Equal(102, s.Payload.Length));
    }

    [Fact]
    public async Task WakeAndVerify_RetriesUntilPingThenWaitsForServicesBeforeTurnedOn()
    {
        var adapter = new AdapterEndpointInfo(
            "eth0",
            "Ethernet",
            "NIC",
            IPAddress.Parse("192.168.1.10"),
            IPAddress.Parse("255.255.255.0"),
            IPAddress.Parse("192.168.1.255"),
            true);

        var transport = new RecordingTransport();
        var sender = new WolSenderService(new FakeNetworkInterfaceService([adapter]), transport, packetsPerBurst: 1, intraBurstDelay: TimeSpan.Zero);

        var offline = new ProbeSnapshot(false, null, "192.168.1.50", false, false, DateTimeOffset.Now);
        var pingOnly = new ProbeSnapshot(true, 1, "192.168.1.50", false, false, DateTimeOffset.Now);
        var servicesReady = new ProbeSnapshot(true, 1, "192.168.1.50", true, true, DateTimeOffset.Now);

        var probe = new SequencedProbeService(new Queue<ProbeSnapshot>([offline, offline, pingOnly, servicesReady]));
        var orchestrator = new WakeOrchestrator(sender, probe, probePollStep: TimeSpan.FromMilliseconds(5));

        var reportedStates = new List<DevicePowerState>();
        var progress = new Progress<WakeProgress>(p => reportedStates.Add(p.State));

        var config = new TargetDeviceConfig
        {
            MacAddress = "AA-BB-CC-DD-EE-FF",
            Hostname = "windows-pc",
            MaxRetryAttempts = 4,
            RetryIntervalSeconds = 2,
            BootServiceTimeoutSeconds = 10
        };

        var result = await orchestrator.WakeAndVerifyAsync(config, progress);

        Assert.Equal(DevicePowerState.TurnedOn, result.State);
        Assert.True(result.LatestProbe?.SmbReady);
        Assert.True(result.LatestProbe?.RdpReady);
        Assert.True(transport.Sent.Count >= 4);
    }

    [Fact]
    public async Task WakeAndVerify_WhenAllRetriesExhausted_ReturnsFailed()
    {
        var adapter = new AdapterEndpointInfo(
            "eth0",
            "Ethernet",
            "NIC",
            IPAddress.Parse("192.168.1.10"),
            IPAddress.Parse("255.255.255.0"),
            IPAddress.Parse("192.168.1.255"),
            true);

        var transport = new RecordingTransport();
        var sender = new WolSenderService(new FakeNetworkInterfaceService([adapter]), transport, packetsPerBurst: 1, intraBurstDelay: TimeSpan.Zero);
        var offline = new ProbeSnapshot(false, null, "192.168.1.50", false, false, DateTimeOffset.Now);
        var probe = new SequencedProbeService(new Queue<ProbeSnapshot>([offline]));
        var orchestrator = new WakeOrchestrator(sender, probe, probePollStep: TimeSpan.FromMilliseconds(5));

        var config = new TargetDeviceConfig
        {
            MacAddress = "AA-BB-CC-DD-EE-FF",
            Hostname = "windows-pc",
            MaxRetryAttempts = 2,
            RetryIntervalSeconds = 1
        };

        // Note: RetryIntervalSeconds has a floor of 2s inside WakeOrchestrator, so test completes in ~4s
        var result = await orchestrator.WakeAndVerifyAsync(config);

        Assert.Equal(DevicePowerState.Failed, result.State);
        Assert.Equal(2, result.Attempt);
    }
}
