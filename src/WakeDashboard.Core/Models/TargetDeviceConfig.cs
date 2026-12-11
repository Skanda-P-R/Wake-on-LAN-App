using System.Text.Json.Serialization;

namespace WakeDashboard.Core.Models;

public enum ShutdownMethod
{
    Agent,
    WindowsRpc
}

public sealed class TargetDeviceConfig
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "Windows 10 PC";

    [JsonPropertyName("hostname")]
    public string Hostname { get; set; } = "windows-pc";

    [JsonPropertyName("macAddress")]
    public string MacAddress { get; set; } = string.Empty;

    [JsonPropertyName("lastKnownIp")]
    public string LastKnownIp { get; set; } = string.Empty;

    [JsonPropertyName("subnetMask")]
    public string SubnetMask { get; set; } = "255.255.255.0";

    [JsonPropertyName("broadcastAddress")]
    public string BroadcastAddress { get; set; } = string.Empty;

    [JsonPropertyName("smbPort")]
    public int SmbPort { get; set; } = 445;

    [JsonPropertyName("rdpPort")]
    public int RdpPort { get; set; } = 3389;

    [JsonPropertyName("shutdownMode")]
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public ShutdownMethod ShutdownMode { get; set; } = ShutdownMethod.Agent;

    [JsonPropertyName("shutdownPort")]
    public int ShutdownPort { get; set; } = 9876;

    [JsonPropertyName("shutdownToken")]
    public string ShutdownToken { get; set; } = string.Empty;

    [JsonPropertyName("maxRetryAttempts")]
    public int MaxRetryAttempts { get; set; } = 12;

    [JsonPropertyName("retryIntervalSeconds")]
    public int RetryIntervalSeconds { get; set; } = 5;

    [JsonPropertyName("bootServiceTimeoutSeconds")]
    public int BootServiceTimeoutSeconds { get; set; } = 60;

    [JsonPropertyName("preferredAdapterId")]
    public string? PreferredAdapterId { get; set; }

    [JsonPropertyName("rdpFullscreen")]
    public bool RdpFullscreen { get; set; } = true;

    [JsonPropertyName("remoteUsername")]
    public string RemoteUsername { get; set; } = string.Empty;

    [JsonPropertyName("minimizeToTray")]
    public bool MinimizeToTray { get; set; } = true;

    [JsonPropertyName("startWithWindows")]
    public bool StartWithWindows { get; set; } = false;

    public string UncPath => $@"\\{(string.IsNullOrWhiteSpace(Hostname) ? LastKnownIp : Hostname.Trim())}";

    public string RemoteTarget => !string.IsNullOrWhiteSpace(Hostname) ? Hostname.Trim() : LastKnownIp.Trim();

    public TargetDeviceConfig Clone() => (TargetDeviceConfig)MemberwiseClone();

    public static TargetDeviceConfig CreateDefault() => new()
    {
        Name = "Windows 10 PC",
        Hostname = "windows-pc",
        SubnetMask = "255.255.255.0",
        SmbPort = 445,
        RdpPort = 3389,
        ShutdownMode = ShutdownMethod.Agent,
        ShutdownPort = 9876,
        MaxRetryAttempts = 12,
        RetryIntervalSeconds = 5,
        BootServiceTimeoutSeconds = 60,
        RdpFullscreen = true,
        MinimizeToTray = true
    };
}
