using System.Text.Json;
using WakeDashboard.Core.Models;

namespace WakeDashboard.Core.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _settingsFilePath;

    public SettingsService(string? settingsFilePath = null)
    {
        if (!string.IsNullOrWhiteSpace(settingsFilePath))
        {
            _settingsFilePath = settingsFilePath;
        }
        else
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "WakeDashboard");
            _settingsFilePath = Path.Combine(dir, "settings.json");
        }
    }

    public TargetDeviceConfig Load()
    {
        try
        {
            if (File.Exists(_settingsFilePath))
            {
                var json = File.ReadAllText(_settingsFilePath);
                var loaded = JsonSerializer.Deserialize<TargetDeviceConfig>(json, JsonOptions);
                if (loaded is not null)
                {
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back to default configuration if file is unreadable or corrupt
        }

        return TargetDeviceConfig.CreateDefault();
    }

    public void Save(TargetDeviceConfig config)
    {
        var dir = Path.GetDirectoryName(_settingsFilePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var json = JsonSerializer.Serialize(config, JsonOptions);
        File.WriteAllText(_settingsFilePath, json);
    }

    public TargetDeviceConfig ImportFromFile(string importFilePath, TargetDeviceConfig current)
    {
        var json = File.ReadAllText(importFilePath);
        var imported = JsonSerializer.Deserialize<TargetDeviceConfig>(json, JsonOptions)
            ?? throw new InvalidDataException("Configuration file is empty or invalid.");

        var merged = current.Clone();
        if (!string.IsNullOrWhiteSpace(imported.Name)) merged.Name = imported.Name;
        if (!string.IsNullOrWhiteSpace(imported.Hostname)) merged.Hostname = imported.Hostname;
        if (!string.IsNullOrWhiteSpace(imported.MacAddress)) merged.MacAddress = imported.MacAddress;
        if (!string.IsNullOrWhiteSpace(imported.LastKnownIp)) merged.LastKnownIp = imported.LastKnownIp;
        if (!string.IsNullOrWhiteSpace(imported.SubnetMask)) merged.SubnetMask = imported.SubnetMask;
        if (!string.IsNullOrWhiteSpace(imported.BroadcastAddress)) merged.BroadcastAddress = imported.BroadcastAddress;
        if (imported.SmbPort > 0) merged.SmbPort = imported.SmbPort;
        if (imported.RdpPort > 0) merged.RdpPort = imported.RdpPort;
        if (imported.ShutdownPort > 0) merged.ShutdownPort = imported.ShutdownPort;
        if (!string.IsNullOrWhiteSpace(imported.ShutdownToken))
        {
            merged.ShutdownToken = imported.ShutdownToken;
            merged.ShutdownMode = ShutdownMethod.Agent;
        }

        return merged;
    }
}
