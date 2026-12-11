namespace WakeDashboard.Core.Models;

public enum DevicePowerState
{
    Checking,
    Offline,
    Waking,
    Booting,
    TurnedOn,
    ShuttingDown,
    Failed
}

public sealed record ProbeSnapshot(
    bool PingSucceeded,
    long? RoundtripMs,
    string? ResolvedIp,
    bool SmbReady,
    bool RdpReady,
    DateTimeOffset CheckedAt)
{
    public bool IsNetworkReachable => PingSucceeded || SmbReady || RdpReady;
    public bool AreServicesReady => SmbReady || RdpReady;
}

public sealed record WakeProgress(
    DevicePowerState State,
    int Attempt,
    int MaxAttempts,
    TimeSpan Elapsed,
    string StatusMessage,
    ProbeSnapshot? LatestProbe);
