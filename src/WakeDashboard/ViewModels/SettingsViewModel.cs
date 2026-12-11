using System.ComponentModel;
using System.Net;
using System.Runtime.CompilerServices;
using WakeDashboard.Core.Models;
using WakeDashboard.Core.Services;

namespace WakeDashboard.ViewModels;

public sealed record AdapterOption(string? Id, string DisplayName);
public sealed record ShutdownMethodOption(ShutdownMethod Method, string DisplayName);

public sealed class SettingsViewModel : INotifyPropertyChanged
{
    private readonly SettingsService _settingsService;
    private readonly INetworkInterfaceService _networkInterfaceService;
    private string _name;
    private string _hostname;
    private string _macAddress;
    private string _lastKnownIp;
    private string _subnetMask;
    private string _broadcastAddress;
    private int _maxRetryAttempts;
    private int _retryIntervalSeconds;
    private int _bootServiceTimeoutSeconds;
    private bool _rdpFullscreen;
    private string _remoteUsername;
    private bool _minimizeToTray;
    private bool _startWithWindows;
    private AdapterOption _selectedAdapter;
    private ShutdownMethodOption _selectedShutdownMethod;
    private int _shutdownPort;
    private string _shutdownToken;
    private string? _validationError;

    public SettingsViewModel(
        TargetDeviceConfig currentConfig,
        SettingsService settingsService,
        INetworkInterfaceService networkInterfaceService)
    {
        _settingsService = settingsService;
        _networkInterfaceService = networkInterfaceService;

        _name = currentConfig.Name;
        _hostname = currentConfig.Hostname;
        _macAddress = currentConfig.MacAddress;
        _lastKnownIp = currentConfig.LastKnownIp;
        _subnetMask = currentConfig.SubnetMask;
        _broadcastAddress = currentConfig.BroadcastAddress;
        _maxRetryAttempts = currentConfig.MaxRetryAttempts;
        _retryIntervalSeconds = currentConfig.RetryIntervalSeconds;
        _bootServiceTimeoutSeconds = currentConfig.BootServiceTimeoutSeconds;
        _rdpFullscreen = currentConfig.RdpFullscreen;
        _remoteUsername = currentConfig.RemoteUsername;
        _minimizeToTray = currentConfig.MinimizeToTray;
        _startWithWindows = currentConfig.StartWithWindows;
        _shutdownPort = currentConfig.ShutdownPort > 0 ? currentConfig.ShutdownPort : 9876;
        _shutdownToken = currentConfig.ShutdownToken;

        ShutdownMethodOptions =
        [
            new ShutdownMethodOption(ShutdownMethod.Agent, "WakeDashboard Agent (Recommended, port 9876)"),
            new ShutdownMethodOption(ShutdownMethod.WindowsRpc, "Windows RPC (shutdown.exe /m)")
        ];
        _selectedShutdownMethod = ShutdownMethodOptions.FirstOrDefault(o => o.Method == currentConfig.ShutdownMode)
            ?? ShutdownMethodOptions[0];

        var options = new List<AdapterOption>
        {
            new(null, "All Active Physical Adapters (Recommended)")
        };

        foreach (var adapter in _networkInterfaceService.GetActiveIPv4Adapters(includeVirtual: true))
        {
            var tag = adapter.IsLikelyPhysical ? "LAN" : "Virtual";
            options.Add(new AdapterOption(adapter.Id, $"{adapter.Name} [{tag}] — {adapter.LocalIp} -> {adapter.BroadcastIp}"));
        }

        AdapterOptions = options;
        _selectedAdapter = options.FirstOrDefault(o => string.Equals(o.Id, currentConfig.PreferredAdapterId, StringComparison.OrdinalIgnoreCase))
            ?? options[0];
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public IReadOnlyList<AdapterOption> AdapterOptions { get; }
    public IReadOnlyList<ShutdownMethodOption> ShutdownMethodOptions { get; }

    public string Name { get => _name; set { _name = value; OnPropertyChanged(); } }
    public string Hostname { get => _hostname; set { _hostname = value; OnPropertyChanged(); } }
    public string MacAddress { get => _macAddress; set { _macAddress = value; OnPropertyChanged(); } }
    public string LastKnownIp { get => _lastKnownIp; set { _lastKnownIp = value; OnPropertyChanged(); } }
    public string SubnetMask { get => _subnetMask; set { _subnetMask = value; OnPropertyChanged(); } }
    public string BroadcastAddress { get => _broadcastAddress; set { _broadcastAddress = value; OnPropertyChanged(); } }
    public int MaxRetryAttempts { get => _maxRetryAttempts; set { _maxRetryAttempts = value; OnPropertyChanged(); } }
    public int RetryIntervalSeconds { get => _retryIntervalSeconds; set { _retryIntervalSeconds = value; OnPropertyChanged(); } }
    public int BootServiceTimeoutSeconds { get => _bootServiceTimeoutSeconds; set { _bootServiceTimeoutSeconds = value; OnPropertyChanged(); } }
    public bool RdpFullscreen { get => _rdpFullscreen; set { _rdpFullscreen = value; OnPropertyChanged(); } }
    public string RemoteUsername { get => _remoteUsername; set { _remoteUsername = value; OnPropertyChanged(); } }
    public bool MinimizeToTray { get => _minimizeToTray; set { _minimizeToTray = value; OnPropertyChanged(); } }
    public bool StartWithWindows { get => _startWithWindows; set { _startWithWindows = value; OnPropertyChanged(); } }

    public AdapterOption SelectedAdapter
    {
        get => _selectedAdapter;
        set { _selectedAdapter = value; OnPropertyChanged(); }
    }

    public ShutdownMethodOption SelectedShutdownMethod
    {
        get => _selectedShutdownMethod;
        set { _selectedShutdownMethod = value; OnPropertyChanged(); }
    }

    public int ShutdownPort { get => _shutdownPort; set { _shutdownPort = value; OnPropertyChanged(); } }
    public string ShutdownToken { get => _shutdownToken; set { _shutdownToken = value; OnPropertyChanged(); } }

    public string? ValidationError
    {
        get => _validationError;
        private set
        {
            _validationError = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasValidationError));
        }
    }

    public bool HasValidationError => !string.IsNullOrWhiteSpace(_validationError);

    public bool TryImportFile(string path)
    {
        try
        {
            var merged = _settingsService.ImportFromFile(path, BuildCandidateConfig(validate: false));
            Name = merged.Name;
            Hostname = merged.Hostname;
            MacAddress = merged.MacAddress;
            LastKnownIp = merged.LastKnownIp;
            SubnetMask = merged.SubnetMask;
            BroadcastAddress = merged.BroadcastAddress;
            if (merged.ShutdownPort > 0) ShutdownPort = merged.ShutdownPort;
            if (!string.IsNullOrWhiteSpace(merged.ShutdownToken))
            {
                ShutdownToken = merged.ShutdownToken;
                SelectedShutdownMethod = ShutdownMethodOptions[0];
            }
            ValidationError = null;
            return true;
        }
        catch (Exception ex)
        {
            ValidationError = $"Failed to import config: {ex.Message}";
            return false;
        }
    }

    public bool TryBuildValidatedConfig(out TargetDeviceConfig? config)
    {
        ValidationError = null;

        if (string.IsNullOrWhiteSpace(Hostname) && string.IsNullOrWhiteSpace(LastKnownIp))
        {
            ValidationError = "Enter a target Hostname (e.g., windows-pc) or Last Known IP.";
            config = null;
            return false;
        }

        if (!MagicPacketBuilder.TryParseMacAddress(MacAddress, out _))
        {
            ValidationError = "Enter a valid 12-hex-digit MAC address (e.g., AA-BB-CC-DD-EE-FF).";
            config = null;
            return false;
        }

        if (!string.IsNullOrWhiteSpace(LastKnownIp) && !IPAddress.TryParse(LastKnownIp.Trim(), out _))
        {
            ValidationError = "Last Known IP is not a valid IPv4 address.";
            config = null;
            return false;
        }

        if (!string.IsNullOrWhiteSpace(SubnetMask) && !IPAddress.TryParse(SubnetMask.Trim(), out _))
        {
            ValidationError = "Subnet Mask is not a valid IPv4 mask.";
            config = null;
            return false;
        }

        if (!string.IsNullOrWhiteSpace(BroadcastAddress) && !IPAddress.TryParse(BroadcastAddress.Trim(), out _))
        {
            ValidationError = "Broadcast Address Override is not a valid IPv4 address.";
            config = null;
            return false;
        }

        config = BuildCandidateConfig(validate: true);
        return true;
    }

    private TargetDeviceConfig BuildCandidateConfig(bool validate)
    {
        var normalizedMac = validate
            ? MagicPacketBuilder.NormalizeMacAddress(MacAddress)
            : MacAddress.Trim();

        return new TargetDeviceConfig
        {
            Name = string.IsNullOrWhiteSpace(Name) ? "Windows 10 PC" : Name.Trim(),
            Hostname = Hostname.Trim(),
            MacAddress = normalizedMac,
            LastKnownIp = LastKnownIp.Trim(),
            SubnetMask = string.IsNullOrWhiteSpace(SubnetMask) ? "255.255.255.0" : SubnetMask.Trim(),
            BroadcastAddress = BroadcastAddress.Trim(),
            SmbPort = 445,
            RdpPort = 3389,
            ShutdownMode = SelectedShutdownMethod.Method,
            ShutdownPort = Math.Clamp(ShutdownPort, 1, 65535),
            ShutdownToken = ShutdownToken.Trim(),
            MaxRetryAttempts = Math.Clamp(MaxRetryAttempts, 1, 60),
            RetryIntervalSeconds = Math.Clamp(RetryIntervalSeconds, 2, 30),
            BootServiceTimeoutSeconds = Math.Clamp(BootServiceTimeoutSeconds, 10, 180),
            PreferredAdapterId = SelectedAdapter.Id,
            RdpFullscreen = RdpFullscreen,
            RemoteUsername = RemoteUsername.Trim(),
            MinimizeToTray = MinimizeToTray,
            StartWithWindows = StartWithWindows
        };
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
}
