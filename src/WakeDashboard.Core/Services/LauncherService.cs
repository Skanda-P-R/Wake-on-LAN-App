using System.Diagnostics;
using System.Text;
using WakeDashboard.Core.Models;

namespace WakeDashboard.Core.Services;

public interface ILauncherService
{
    void OpenNetworkFiles(TargetDeviceConfig config, string? preferredIp = null);
    void OpenRemoteDesktop(TargetDeviceConfig config, string? preferredIp = null);
    void OpenCredentialManager();
}

public sealed class LauncherService : ILauncherService
{
    private readonly string _rdpProfilePath;

    public LauncherService(string? appDataDirectory = null)
    {
        var baseDir = appDataDirectory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "WakeDashboard");
        _rdpProfilePath = Path.Combine(baseDir, "target-connection.rdp");
    }

    public void OpenNetworkFiles(TargetDeviceConfig config, string? preferredIp = null)
    {
        var host = !string.IsNullOrWhiteSpace(config.Hostname)
            ? config.Hostname.Trim()
            : (!string.IsNullOrWhiteSpace(preferredIp) ? preferredIp.Trim() : config.LastKnownIp.Trim());

        if (string.IsNullOrWhiteSpace(host))
        {
            throw new InvalidOperationException("No hostname or IP address is configured for network file access.");
        }

        var uncPath = $@"\\{host}";
        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = $"\"{uncPath}\"",
            UseShellExecute = true
        });
    }

    public void OpenRemoteDesktop(TargetDeviceConfig config, string? preferredIp = null)
    {
        var target = !string.IsNullOrWhiteSpace(config.Hostname)
            ? config.Hostname.Trim()
            : (!string.IsNullOrWhiteSpace(preferredIp) ? preferredIp.Trim() : config.LastKnownIp.Trim());

        if (string.IsNullOrWhiteSpace(target))
        {
            throw new InvalidOperationException("No hostname or IP address is configured for Remote Desktop.");
        }

        var addressWithPort = config.RdpPort is > 0 and not 3389
            ? $"{target}:{config.RdpPort}"
            : target;

        var dir = Path.GetDirectoryName(_rdpProfilePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var rdpContent = BuildRdpFileContent(addressWithPort, config.RdpFullscreen, config.RemoteUsername);
        File.WriteAllText(_rdpProfilePath, rdpContent, Encoding.Unicode);

        Process.Start(new ProcessStartInfo
        {
            FileName = "mstsc.exe",
            Arguments = $"\"{_rdpProfilePath}\"",
            UseShellExecute = true
        });
    }

    public void OpenCredentialManager()
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = "control.exe",
            Arguments = "/name Microsoft.CredentialManager",
            UseShellExecute = true
        });
    }

    public static string BuildRdpFileContent(string fullAddress, bool fullscreen, string? username)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"full address:s:{fullAddress}");
        sb.AppendLine($"screen mode id:i:{(fullscreen ? 2 : 1)}");
        sb.AppendLine("use multimon:i:0");
        sb.AppendLine("session bpp:i:32");
        sb.AppendLine("compression:i:1");
        sb.AppendLine("keyboardhook:i:2");
        sb.AppendLine("audiocapturemode:i:0");
        sb.AppendLine("audiomode:i:0");
        sb.AppendLine("redirectclipboard:i:1");
        sb.AppendLine("redirectprinters:i:0");
        sb.AppendLine("autoreconnection enabled:i:1");
        sb.AppendLine("prompt for credentials:i:1");

        if (!string.IsNullOrWhiteSpace(username))
        {
            sb.AppendLine($"username:s:{username.Trim()}");
        }

        return sb.ToString();
    }
}
