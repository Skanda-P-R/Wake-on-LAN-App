using System.Diagnostics;
using WakeDashboard.Core.Models;

namespace WakeDashboard.Core.Services;

public sealed class WakeOrchestrator
{
    private readonly IWolSenderService _wolSender;
    private readonly IHostProbeService _probeService;
    private readonly TimeSpan _probePollStep;

    public WakeOrchestrator(
        IWolSenderService wolSender,
        IHostProbeService probeService,
        TimeSpan? probePollStep = null)
    {
        _wolSender = wolSender;
        _probeService = probeService;
        _probePollStep = probePollStep ?? TimeSpan.FromMilliseconds(1500);
    }

    public async Task<WakeProgress> WakeAndVerifyAsync(
        TargetDeviceConfig config,
        IProgress<WakeProgress>? progress = null,
        Action<WakeAttemptLog>? log = null,
        CancellationToken cancellationToken = default)
    {
        var stopwatch = Stopwatch.StartNew();
        var maxAttempts = Math.Max(1, config.MaxRetryAttempts);
        var retryInterval = TimeSpan.FromSeconds(Math.Max(2, config.RetryIntervalSeconds));
        var bootTimeout = TimeSpan.FromSeconds(Math.Max(10, config.BootServiceTimeoutSeconds));

        // 0. Pre-check if the PC is already awake and ready
        var initialProbe = await _probeService.ProbeAsync(config, cancellationToken).ConfigureAwait(false);
        if (initialProbe.AreServicesReady)
        {
            var alreadyOn = new WakeProgress(
                DevicePowerState.TurnedOn,
                0,
                maxAttempts,
                stopwatch.Elapsed,
                "PC is already turned on and ready.",
                initialProbe);
            progress?.Report(alreadyOn);
            log?.Invoke(new WakeAttemptLog(DateTimeOffset.Now, "INFO", "Target PC is already turned on (services reachable)."));
            return alreadyOn;
        }

        if (initialProbe.IsNetworkReachable)
        {
            return await WaitForServicesAsync(config, initialProbe, 0, maxAttempts, bootTimeout, stopwatch, progress, log, cancellationToken)
                .ConfigureAwait(false);
        }

        // 1. Retry loop: send magic packet bursts and probe until network responds
        ProbeSnapshot? latestProbe = initialProbe;
        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var wakingStatus = new WakeProgress(
                DevicePowerState.Waking,
                attempt,
                maxAttempts,
                stopwatch.Elapsed,
                $"Sending Magic Packet (Attempt {attempt} of {maxAttempts})...",
                latestProbe);
            progress?.Report(wakingStatus);

            var packetsSent = await _wolSender.SendMagicPacketBurstAsync(config, log, cancellationToken).ConfigureAwait(false);
            log?.Invoke(new WakeAttemptLog(
                DateTimeOffset.Now,
                "INFO",
                $"Attempt {attempt}/{maxAttempts}: transmitted {packetsSent} Magic Packet(s) to {config.MacAddress}."));

            var attemptDeadline = stopwatch.Elapsed + retryInterval;
            while (stopwatch.Elapsed < attemptDeadline)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var remaining = attemptDeadline - stopwatch.Elapsed;
                var delay = remaining < _probePollStep ? remaining : _probePollStep;
                if (delay > TimeSpan.Zero)
                {
                    await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
                }

                latestProbe = await _probeService.ProbeAsync(config, cancellationToken).ConfigureAwait(false);

                if (latestProbe.AreServicesReady)
                {
                    var ready = new WakeProgress(
                        DevicePowerState.TurnedOn,
                        attempt,
                        maxAttempts,
                        stopwatch.Elapsed,
                        "PC is turned on and ready.",
                        latestProbe);
                    progress?.Report(ready);
                    log?.Invoke(new WakeAttemptLog(
                        DateTimeOffset.Now,
                        "INFO",
                        $"PC came online on attempt {attempt} ({stopwatch.Elapsed.TotalSeconds:F1}s)."));
                    return ready;
                }

                if (latestProbe.IsNetworkReachable)
                {
                    return await WaitForServicesAsync(
                        config,
                        latestProbe,
                        attempt,
                        maxAttempts,
                        bootTimeout,
                        stopwatch,
                        progress,
                        log,
                        cancellationToken).ConfigureAwait(false);
                }
            }
        }

        var failed = new WakeProgress(
            DevicePowerState.Failed,
            maxAttempts,
            maxAttempts,
            stopwatch.Elapsed,
            $"PC did not respond after {maxAttempts} attempts. Check Ethernet link, BIOS WoL, or run Configure-TargetPC.ps1 on {config.Hostname}.",
            latestProbe);
        progress?.Report(failed);
        log?.Invoke(new WakeAttemptLog(DateTimeOffset.Now, "ERROR", failed.StatusMessage));
        return failed;
    }

    private async Task<WakeProgress> WaitForServicesAsync(
        TargetDeviceConfig config,
        ProbeSnapshot latestProbe,
        int attempt,
        int maxAttempts,
        TimeSpan bootTimeout,
        Stopwatch stopwatch,
        IProgress<WakeProgress>? progress,
        Action<WakeAttemptLog>? log,
        CancellationToken cancellationToken)
    {
        log?.Invoke(new WakeAttemptLog(
            DateTimeOffset.Now,
            "INFO",
            $"Network ping succeeded ({latestProbe.ResolvedIp}). Waiting for Windows File Sharing (SMB) & Remote Desktop..."));

        var serviceDeadline = stopwatch.Elapsed + bootTimeout;

        while (true)
        {
            var booting = new WakeProgress(
                DevicePowerState.Booting,
                attempt,
                maxAttempts,
                stopwatch.Elapsed,
                "PC powered on! Waiting for Windows File Sharing & Remote Connection services...",
                latestProbe);
            progress?.Report(booting);

            if (stopwatch.Elapsed >= serviceDeadline)
            {
                // Ping is alive even if SMB/RDP ports haven't opened (e.g., firewall blocked or still booting)
                var partial = new WakeProgress(
                    DevicePowerState.TurnedOn,
                    attempt,
                    maxAttempts,
                    stopwatch.Elapsed,
                    "PC is turned on (network reachable; check SMB/RDP firewall if actions fail).",
                    latestProbe);
                progress?.Report(partial);
                log?.Invoke(new WakeAttemptLog(
                    DateTimeOffset.Now,
                    "WARN",
                    "PC is pingable, but SMB (445) / RDP (3389) did not respond within boot timeout. Marking as Turned On."));
                return partial;
            }

            await Task.Delay(_probePollStep, cancellationToken).ConfigureAwait(false);
            latestProbe = await _probeService.ProbeAsync(config, cancellationToken).ConfigureAwait(false);

            if (latestProbe.AreServicesReady)
            {
                var ready = new WakeProgress(
                    DevicePowerState.TurnedOn,
                    attempt,
                    maxAttempts,
                    stopwatch.Elapsed,
                    "PC is turned on and ready.",
                    latestProbe);
                progress?.Report(ready);
                log?.Invoke(new WakeAttemptLog(
                    DateTimeOffset.Now,
                    "INFO",
                    $"Services ready in {stopwatch.Elapsed.TotalSeconds:F1}s (SMB={latestProbe.SmbReady}, RDP={latestProbe.RdpReady})."));
                return ready;
            }
        }
    }
}
