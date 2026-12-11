using WakeDashboard.Core.Models;
using WakeDashboard.Core.Services;
using Xunit;

namespace WakeDashboard.Tests;

public sealed class SettingsServiceTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(Path.GetTempPath(), "WakeDashboardTests_" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void SaveAndLoad_RoundTripsConfig()
    {
        Directory.CreateDirectory(_tempDir);
        var path = Path.Combine(_tempDir, "settings.json");
        var service = new SettingsService(path);

        var config = new TargetDeviceConfig
        {
            Name = "Office Win10",
            Hostname = "windows-pc",
            MacAddress = "AA-BB-CC-DD-EE-FF",
            LastKnownIp = "192.168.1.50",
            MaxRetryAttempts = 10
        };

        service.Save(config);
        var loaded = service.Load();

        Assert.Equal("Office Win10", loaded.Name);
        Assert.Equal("windows-pc", loaded.Hostname);
        Assert.Equal("AA-BB-CC-DD-EE-FF", loaded.MacAddress);
        Assert.Equal(10, loaded.MaxRetryAttempts);
    }

    [Fact]
    public void ImportFromFile_MergesNetworkFieldsWhilePreservingUserPreferences()
    {
        Directory.CreateDirectory(_tempDir);
        var importPath = Path.Combine(_tempDir, "windows-pc-config.json");
        File.WriteAllText(importPath, """
            {
              "name": "WINDOWS-PC",
              "hostname": "windows-pc",
              "macAddress": "AA-BB-CC-DD-EE-FF",
              "lastKnownIp": "192.168.1.50",
              "subnetMask": "255.255.255.0",
              "broadcastAddress": "192.168.1.255",
              "shutdownPort": 9876,
              "shutdownToken": "sample-import-token"
            }
            """);

        var current = new TargetDeviceConfig
        {
            MaxRetryAttempts = 15,
            RemoteUsername = "testuser",
            RdpFullscreen = false
        };

        var service = new SettingsService(Path.Combine(_tempDir, "settings.json"));
        var merged = service.ImportFromFile(importPath, current);

        Assert.Equal("AA-BB-CC-DD-EE-FF", merged.MacAddress);
        Assert.Equal("192.168.1.255", merged.BroadcastAddress);
        Assert.Equal(9876, merged.ShutdownPort);
        Assert.Equal("sample-import-token", merged.ShutdownToken);
        Assert.Equal(ShutdownMethod.Agent, merged.ShutdownMode);
        Assert.Equal(15, merged.MaxRetryAttempts);
        Assert.Equal("testuser", merged.RemoteUsername);
        Assert.False(merged.RdpFullscreen);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }
}
