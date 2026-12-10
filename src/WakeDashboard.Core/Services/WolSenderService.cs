using System.Net;
using System.Net.Sockets;
using WakeDashboard.Core.Models;

namespace WakeDashboard.Core.Services;

public interface IWolTransport
{
    Task SendPacketAsync(IPAddress localIp, IPEndPoint destination, byte[] payload, CancellationToken cancellationToken);
}

public sealed class UdpWolTransport : IWolTransport
{
    public async Task SendPacketAsync(IPAddress localIp, IPEndPoint destination, byte[] payload, CancellationToken cancellationToken)
    {
        using var client = new UdpClient(new IPEndPoint(localIp, 0));
        client.EnableBroadcast = true;
        await client.SendAsync(payload.AsMemory(), destination, cancellationToken).ConfigureAwait(false);
    }
}

public interface IWolSenderService
{
    Task<int> SendMagicPacketBurstAsync(
        TargetDeviceConfig config,
        Action<WakeAttemptLog>? log = null,
        CancellationToken cancellationToken = default);
}

public sealed class WolSenderService : IWolSenderService
{
    private static readonly int[] DefaultWolPorts = [9, 7];
    private readonly INetworkInterfaceService _networkInterfaceService;
    private readonly IWolTransport _transport;
    private readonly int _packetsPerBurst;
    private readonly TimeSpan _intraBurstDelay;

    public WolSenderService(
        INetworkInterfaceService networkInterfaceService,
        IWolTransport? transport = null,
        int packetsPerBurst = 3,
        TimeSpan? intraBurstDelay = null)
    {
        _networkInterfaceService = networkInterfaceService;
        _transport = transport ?? new UdpWolTransport();
        _packetsPerBurst = Math.Max(1, packetsPerBurst);
        _intraBurstDelay = intraBurstDelay ?? TimeSpan.FromMilliseconds(100);
    }

    public async Task<int> SendMagicPacketBurstAsync(
        TargetDeviceConfig config,
        Action<WakeAttemptLog>? log = null,
        CancellationToken cancellationToken = default)
    {
        var packet = MagicPacketBuilder.Build(config.MacAddress);
        var adapters = _networkInterfaceService.GetActiveIPv4Adapters();

        if (!string.IsNullOrWhiteSpace(config.PreferredAdapterId))
        {
            var matched = adapters.Where(a => string.Equals(a.Id, config.PreferredAdapterId, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matched.Count > 0)
            {
                adapters = matched;
            }
        }

        if (adapters.Count == 0)
        {
            // Fallback to unbound OS routing if no active IPv4 adapters were enumerated
            adapters =
            [
                new AdapterEndpointInfo(
                    "default",
                    "Default Interface",
                    "OS Default Routing",
                    IPAddress.Any,
                    IPAddress.Parse("255.255.255.0"),
                    IPAddress.Broadcast,
                    true)
            ];
        }

        IPAddress? configuredBroadcast = null;
        if (!string.IsNullOrWhiteSpace(config.BroadcastAddress) &&
            IPAddress.TryParse(config.BroadcastAddress.Trim(), out var parsedBroadcast))
        {
            configuredBroadcast = parsedBroadcast;
        }
        else if (!string.IsNullOrWhiteSpace(config.LastKnownIp) &&
                 !string.IsNullOrWhiteSpace(config.SubnetMask) &&
                 IPAddress.TryParse(config.LastKnownIp.Trim(), out var parsedLastIp) &&
                 IPAddress.TryParse(config.SubnetMask.Trim(), out var parsedMask))
        {
            configuredBroadcast = NetworkInterfaceService.CalculateBroadcastAddress(parsedLastIp, parsedMask);
        }

        var totalPacketsSent = 0;

        for (var burstIndex = 0; burstIndex < _packetsPerBurst; burstIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            foreach (var adapter in adapters)
            {
                var targets = new HashSet<IPAddress>
                {
                    adapter.BroadcastIp,
                    IPAddress.Broadcast
                };

                if (configuredBroadcast is not null)
                {
                    targets.Add(configuredBroadcast);
                }

                foreach (var targetIp in targets)
                {
                    foreach (var port in DefaultWolPorts)
                    {
                        var endpoint = new IPEndPoint(targetIp, port);
                        try
                        {
                            await _transport.SendPacketAsync(adapter.LocalIp, endpoint, packet, cancellationToken).ConfigureAwait(false);
                            totalPacketsSent++;
                            if (burstIndex == 0)
                            {
                                log?.Invoke(new WakeAttemptLog(
                                    DateTimeOffset.Now,
                                    "INFO",
                                    $"Sent Magic Packet via {adapter.Name} ({adapter.LocalIp}) -> {endpoint}"));
                            }
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            log?.Invoke(new WakeAttemptLog(
                                DateTimeOffset.Now,
                                "WARN",
                                $"Send failed via {adapter.Name} ({adapter.LocalIp}) -> {endpoint}: {ex.Message}"));
                        }
                    }
                }
            }

            if (burstIndex < _packetsPerBurst - 1 && _intraBurstDelay > TimeSpan.Zero)
            {
                await Task.Delay(_intraBurstDelay, cancellationToken).ConfigureAwait(false);
            }
        }

        return totalPacketsSent;
    }
}
