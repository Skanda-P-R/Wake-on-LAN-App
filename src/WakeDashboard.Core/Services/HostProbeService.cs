using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using WakeDashboard.Core.Models;

namespace WakeDashboard.Core.Services;

public interface IHostProbeService
{
    Task<ProbeSnapshot> ProbeAsync(TargetDeviceConfig config, CancellationToken cancellationToken = default);
}

public sealed class HostProbeService : IHostProbeService
{
    private readonly int _pingTimeoutMs;
    private readonly int _tcpTimeoutMs;

    public HostProbeService(int pingTimeoutMs = 1200, int tcpTimeoutMs = 1500)
    {
        _pingTimeoutMs = pingTimeoutMs;
        _tcpTimeoutMs = tcpTimeoutMs;
    }

    public async Task<ProbeSnapshot> ProbeAsync(TargetDeviceConfig config, CancellationToken cancellationToken = default)
    {
        var resolvedIp = await ResolveIPv4Async(config, cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(resolvedIp))
        {
            return new ProbeSnapshot(
                PingSucceeded: false,
                RoundtripMs: null,
                ResolvedIp: null,
                SmbReady: false,
                RdpReady: false,
                CheckedAt: DateTimeOffset.Now);
        }

        var pingTask = CheckPingAsync(resolvedIp, cancellationToken);
        var smbTask = CheckTcpPortAsync(resolvedIp, config.SmbPort, cancellationToken);
        var rdpTask = CheckTcpPortAsync(resolvedIp, config.RdpPort, cancellationToken);

        await Task.WhenAll(pingTask, smbTask, rdpTask).ConfigureAwait(false);

        var (pingOk, rtt) = pingTask.Result;
        return new ProbeSnapshot(
            PingSucceeded: pingOk,
            RoundtripMs: rtt,
            ResolvedIp: resolvedIp,
            SmbReady: smbTask.Result,
            RdpReady: rdpTask.Result,
            CheckedAt: DateTimeOffset.Now);
    }

    private static async Task<string?> ResolveIPv4Async(TargetDeviceConfig config, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(config.Hostname))
        {
            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                cts.CancelAfter(1200);
                var addresses = await Dns.GetHostAddressesAsync(config.Hostname.Trim(), AddressFamily.InterNetwork, cts.Token)
                    .ConfigureAwait(false);
                var lanIp = addresses.FirstOrDefault(ip => !IPAddress.IsLoopback(ip));
                if (lanIp is not null)
                {
                    return lanIp.ToString();
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Hostname resolution timed out; fall back to LastKnownIp below
            }
            catch (SocketException)
            {
                // Hostname not currently resolvable; fall back to LastKnownIp below
            }
        }

        return !string.IsNullOrWhiteSpace(config.LastKnownIp) &&
               IPAddress.TryParse(config.LastKnownIp.Trim(), out var parsed)
            ? parsed.ToString()
            : null;
    }

    private async Task<(bool Success, long? RoundtripMs)> CheckPingAsync(string ipAddress, CancellationToken cancellationToken)
    {
        try
        {
            using var ping = new Ping();
            cancellationToken.ThrowIfCancellationRequested();
            var reply = await ping.SendPingAsync(ipAddress, _pingTimeoutMs).WaitAsync(cancellationToken).ConfigureAwait(false);
            return reply.Status == IPStatus.Success
                ? (true, reply.RoundtripTime)
                : (false, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return (false, null);
        }
    }

    private async Task<bool> CheckTcpPortAsync(string ipAddress, int port, CancellationToken cancellationToken)
    {
        if (port <= 0)
        {
            return false;
        }

        try
        {
            using var client = new TcpClient();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(_tcpTimeoutMs);
            await client.ConnectAsync(ipAddress, port, cts.Token).ConfigureAwait(false);
            return client.Connected;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return false;
        }
    }
}
