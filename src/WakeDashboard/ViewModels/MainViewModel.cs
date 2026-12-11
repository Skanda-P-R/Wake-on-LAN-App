using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using WakeDashboard.Core.Models;
using WakeDashboard.Core.Services;

namespace WakeDashboard.ViewModels;

public sealed class MainViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly SettingsService _settingsService;
    private readonly INetworkInterfaceService _networkInterfaceService;
    private readonly IHostProbeService _probeService;
    private readonly WakeOrchestrator _orchestrator;
    private readonly ILauncherService _launcherService;
    private readonly IRemoteShutdownService _shutdownService;

    private CancellationTokenSource? _wakeCts;
    private CancellationTokenSource? _monitorCts;
    private TargetDeviceConfig _config;
    private DevicePowerState _powerState = DevicePowerState.Checking;
    private ProbeSnapshot? _latestProbe;
    private string _statusTitle = "Checking Status...";
    private string _statusSubtitle = "Probing network for windows-pc...";
    private int _currentAttempt;
    private int _maxAttempts = 12;
    private double _progressPercent;
    private string _localAdaptersSummary = "Scanning local network adapters...";
    private bool _showLogs;
    private string? _actionErrorMessage;

    public MainViewModel(
        SettingsService settingsService,
        INetworkInterfaceService networkInterfaceService,
        IHostProbeService probeService,
        WakeOrchestrator orchestrator,
        ILauncherService launcherService,
        IRemoteShutdownService shutdownService)
    {
        _settingsService = settingsService;
        _networkInterfaceService = networkInterfaceService;
        _probeService = probeService;
        _orchestrator = orchestrator;
        _launcherService = launcherService;
        _shutdownService = shutdownService;

        _config = _settingsService.Load();
        _maxAttempts = Math.Max(1, _config.MaxRetryAttempts);

        TurnOnCommand = new AsyncRelayCommand(TurnOnAsync, () => !IsBusyTransition);
        CancelWakeCommand = new RelayCommand(CancelWake, () => IsWakingOrBooting);
        RefreshStatusCommand = new AsyncRelayCommand(RefreshProbeAsync, () => !IsBusyTransition);
        OpenNetworkFilesCommand = new RelayCommand(OpenNetworkFiles, () => IsTurnedOn);
        OpenRemoteConnectionCommand = new RelayCommand(OpenRemoteConnection, () => IsTurnedOn);
        ShutdownCommand = new AsyncRelayCommand(ShutdownAsync, () => IsTurnedOn);
        OpenCredentialManagerCommand = new RelayCommand(OpenCredentialManager);
        ToggleLogsCommand = new RelayCommand(() => ShowLogs = !ShowLogs);
        ClearLogsCommand = new RelayCommand(() => Logs.Clear());
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action<string, string>? WakeCompletedNotificationRequested;
    public Func<string, (bool Confirmed, bool Force)>? ConfirmShutdownPrompt { get; set; }

    public ObservableCollection<string> Logs { get; } = [];

    public TargetDeviceConfig Config
    {
        get => _config;
        private set
        {
            _config = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DeviceDisplayName));
            OnPropertyChanged(nameof(HostnameDisplay));
            OnPropertyChanged(nameof(MacAddressDisplay));
            OnPropertyChanged(nameof(UncPathDisplay));
            OnPropertyChanged(nameof(NeedsMacSetup));
        }
    }

    public string DeviceDisplayName => string.IsNullOrWhiteSpace(_config.Name) ? "Windows 10 PC" : _config.Name;
    public string HostnameDisplay => string.IsNullOrWhiteSpace(_config.Hostname) ? "Not set" : _config.Hostname;
    public string MacAddressDisplay => string.IsNullOrWhiteSpace(_config.MacAddress) ? "Not configured (open Settings)" : _config.MacAddress;
    public string UncPathDisplay => _config.UncPath;
    public bool NeedsMacSetup => !MagicPacketBuilder.TryParseMacAddress(_config.MacAddress, out _);

    public DevicePowerState PowerState
    {
        get => _powerState;
        private set
        {
            if (_powerState == value) return;
            _powerState = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsOfflineOrFailed));
            OnPropertyChanged(nameof(IsWakingOrBooting));
            OnPropertyChanged(nameof(IsShuttingDown));
            OnPropertyChanged(nameof(IsBusyTransition));
            OnPropertyChanged(nameof(IsTurnedOn));
            OnPropertyChanged(nameof(IsFailed));
            OnPropertyChanged(nameof(IsChecking));
            TurnOnCommand.RaiseCanExecuteChanged();
            CancelWakeCommand.RaiseCanExecuteChanged();
            RefreshStatusCommand.RaiseCanExecuteChanged();
            OpenNetworkFilesCommand.RaiseCanExecuteChanged();
            OpenRemoteConnectionCommand.RaiseCanExecuteChanged();
            ShutdownCommand.RaiseCanExecuteChanged();
        }
    }

    public bool IsChecking => _powerState == DevicePowerState.Checking;
    public bool IsOfflineOrFailed => _powerState is DevicePowerState.Offline or DevicePowerState.Failed;
    public bool IsWakingOrBooting => _powerState is DevicePowerState.Waking or DevicePowerState.Booting;
    public bool IsShuttingDown => _powerState == DevicePowerState.ShuttingDown;
    public bool IsBusyTransition => IsWakingOrBooting || IsShuttingDown;
    public bool IsTurnedOn => _powerState == DevicePowerState.TurnedOn;
    public bool IsFailed => _powerState == DevicePowerState.Failed;

    public string StatusTitle
    {
        get => _statusTitle;
        private set { _statusTitle = value; OnPropertyChanged(); }
    }

    public string StatusSubtitle
    {
        get => _statusSubtitle;
        private set { _statusSubtitle = value; OnPropertyChanged(); }
    }

    public int CurrentAttempt
    {
        get => _currentAttempt;
        private set { _currentAttempt = value; OnPropertyChanged(); }
    }

    public int MaxAttempts
    {
        get => _maxAttempts;
        private set { _maxAttempts = value; OnPropertyChanged(); }
    }

    public double ProgressPercent
    {
        get => _progressPercent;
        private set { _progressPercent = value; OnPropertyChanged(); }
    }

    public string LocalAdaptersSummary
    {
        get => _localAdaptersSummary;
        private set { _localAdaptersSummary = value; OnPropertyChanged(); }
    }

    public bool ShowLogs
    {
        get => _showLogs;
        set { _showLogs = value; OnPropertyChanged(); }
    }

    public string? ActionErrorMessage
    {
        get => _actionErrorMessage;
        private set
        {
            _actionErrorMessage = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasActionError));
        }
    }

    public bool HasActionError => !string.IsNullOrWhiteSpace(_actionErrorMessage);

    public bool SmbReady => _latestProbe?.SmbReady ?? false;
    public bool RdpReady => _latestProbe?.RdpReady ?? false;
    public string ResolvedIpText => !string.IsNullOrWhiteSpace(_latestProbe?.ResolvedIp)
        ? _latestProbe.ResolvedIp!
        : (string.IsNullOrWhiteSpace(_config.LastKnownIp) ? "Unknown" : _config.LastKnownIp);
    public string LatencyText => _latestProbe?.RoundtripMs is long rtt ? $"{rtt} ms" : "—";

    public AsyncRelayCommand TurnOnCommand { get; }
    public RelayCommand CancelWakeCommand { get; }
    public AsyncRelayCommand RefreshStatusCommand { get; }
    public RelayCommand OpenNetworkFilesCommand { get; }
    public RelayCommand OpenRemoteConnectionCommand { get; }
    public AsyncRelayCommand ShutdownCommand { get; }
    public RelayCommand OpenCredentialManagerCommand { get; }
    public RelayCommand ToggleLogsCommand { get; }
    public RelayCommand ClearLogsCommand { get; }

    public void StartBackgroundMonitoring()
    {
        if (_monitorCts is not null)
        {
            return;
        }

        RefreshLocalAdaptersSummary();
        _monitorCts = new CancellationTokenSource();
        _ = MonitorLoopAsync(_monitorCts.Token);
    }

    public void RefreshLocalAdaptersSummary()
    {
        var adapters = _networkInterfaceService.GetActiveIPv4Adapters();
        if (adapters.Count == 0)
        {
            LocalAdaptersSummary = "No active IPv4 LAN adapters detected";
            return;
        }

        if (!string.IsNullOrWhiteSpace(_config.PreferredAdapterId))
        {
            var preferred = adapters.FirstOrDefault(a => string.Equals(a.Id, _config.PreferredAdapterId, StringComparison.OrdinalIgnoreCase));
            if (preferred is not null)
            {
                LocalAdaptersSummary = $"Pinned Adapter: {preferred.Name} ({preferred.LocalIp} -> {preferred.BroadcastIp})";
                return;
            }
        }

        LocalAdaptersSummary = "Sending via: " + string.Join(" | ", adapters.Select(a => $"{a.Name} ({a.LocalIp} -> {a.BroadcastIp})"));
    }

    public void ApplyUpdatedConfig(TargetDeviceConfig updated)
    {
        Config = updated;
        _settingsService.Save(updated);
        MaxAttempts = Math.Max(1, updated.MaxRetryAttempts);
        RefreshLocalAdaptersSummary();
        AppendLog(new WakeAttemptLog(DateTimeOffset.Now, "INFO", $"Saved settings for {updated.Hostname} ({updated.MacAddress})."));
        _ = RefreshProbeAsync();
    }

    private async Task MonitorLoopAsync(CancellationToken ct)
    {
        await RefreshProbeAsync().ConfigureAwait(false);

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(10));
        try
        {
            while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                if (!IsBusyTransition)
                {
                    await RefreshProbeAsync().ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown
        }
    }

    public async Task RefreshProbeAsync()
    {
        if (IsBusyTransition)
        {
            return;
        }

        try
        {
            var snapshot = await _probeService.ProbeAsync(_config).ConfigureAwait(false);
            RunOnUiThread(() => ApplyProbeSnapshot(snapshot));
        }
        catch
        {
            // Ignore transient background probe errors
        }
    }

    private void ApplyProbeSnapshot(ProbeSnapshot snapshot)
    {
        _latestProbe = snapshot;
        OnPropertyChanged(nameof(SmbReady));
        OnPropertyChanged(nameof(RdpReady));
        OnPropertyChanged(nameof(ResolvedIpText));
        OnPropertyChanged(nameof(LatencyText));

        if (!string.IsNullOrWhiteSpace(snapshot.ResolvedIp) &&
            !string.Equals(_config.LastKnownIp, snapshot.ResolvedIp, StringComparison.Ordinal))
        {
            _config.LastKnownIp = snapshot.ResolvedIp;
            _settingsService.Save(_config);
        }

        if (snapshot.AreServicesReady || snapshot.IsNetworkReachable)
        {
            PowerState = DevicePowerState.TurnedOn;
            StatusTitle = "Turned On";
            StatusSubtitle = snapshot.AreServicesReady
                ? $"Ready on {snapshot.ResolvedIp} — choose File Manager or Remote Connection below."
                : $"Online on {snapshot.ResolvedIp} (ping succeeded; checking SMB/RDP readiness).";
            ProgressPercent = 100;
            ActionErrorMessage = null;
        }
        else if (PowerState != DevicePowerState.Failed)
        {
            PowerState = DevicePowerState.Offline;
            StatusTitle = "Offline";
            StatusSubtitle = NeedsMacSetup
                ? "Configure the target MAC address in Settings (or import windows-pc-config.json)."
                : $"Ready to wake {_config.Hostname} ({_config.MacAddress}).";
            ProgressPercent = 0;
        }
    }

    public async Task TurnOnAsync()
    {
        ActionErrorMessage = null;

        if (NeedsMacSetup)
        {
            ActionErrorMessage = "Please enter a valid MAC address in Settings (or import windows-pc-config.json) before waking.";
            return;
        }

        _wakeCts?.Cancel();
        _wakeCts?.Dispose();
        _wakeCts = new CancellationTokenSource();
        var ct = _wakeCts.Token;

        MaxAttempts = Math.Max(1, _config.MaxRetryAttempts);
        CurrentAttempt = 1;
        ProgressPercent = 5;
        PowerState = DevicePowerState.Waking;
        StatusTitle = "Waking Up...";
        StatusSubtitle = $"Sending Magic Packet (Attempt 1 of {MaxAttempts})...";
        RefreshLocalAdaptersSummary();

        var progress = new Progress<WakeProgress>(update => RunOnUiThread(() => HandleWakeProgress(update)));
        Action<WakeAttemptLog> logHandler = entry => RunOnUiThread(() => AppendLog(entry));

        try
        {
            var finalResult = await _orchestrator.WakeAndVerifyAsync(_config, progress, logHandler, ct).ConfigureAwait(false);
            RunOnUiThread(() =>
            {
                HandleWakeProgress(finalResult);
                if (finalResult.State == DevicePowerState.TurnedOn)
                {
                    WakeCompletedNotificationRequested?.Invoke(
                        $"{DeviceDisplayName} is Turned On",
                        $"You can now open {_config.UncPath} or connect via Remote Desktop.");
                }
            });
        }
        catch (OperationCanceledException)
        {
            RunOnUiThread(() =>
            {
                AppendLog(new WakeAttemptLog(DateTimeOffset.Now, "INFO", "Wake attempt cancelled by user."));
                PowerState = DevicePowerState.Offline;
                StatusTitle = "Cancelled";
                StatusSubtitle = "Wake attempt was cancelled.";
                ProgressPercent = 0;
            });
            await RefreshProbeAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            RunOnUiThread(() =>
            {
                AppendLog(new WakeAttemptLog(DateTimeOffset.Now, "ERROR", ex.Message));
                PowerState = DevicePowerState.Failed;
                StatusTitle = "Wake Failed";
                StatusSubtitle = ex.Message;
                ProgressPercent = 0;
            });
        }
    }

    private void HandleWakeProgress(WakeProgress update)
    {
        if (update.LatestProbe is not null)
        {
            _latestProbe = update.LatestProbe;
            OnPropertyChanged(nameof(SmbReady));
            OnPropertyChanged(nameof(RdpReady));
            OnPropertyChanged(nameof(ResolvedIpText));
            OnPropertyChanged(nameof(LatencyText));

            if (!string.IsNullOrWhiteSpace(update.LatestProbe.ResolvedIp) &&
                !string.Equals(_config.LastKnownIp, update.LatestProbe.ResolvedIp, StringComparison.Ordinal))
            {
                _config.LastKnownIp = update.LatestProbe.ResolvedIp;
                _settingsService.Save(_config);
            }
        }

        CurrentAttempt = update.Attempt;
        MaxAttempts = Math.Max(1, update.MaxAttempts);
        PowerState = update.State;
        StatusSubtitle = update.StatusMessage;

        switch (update.State)
        {
            case DevicePowerState.Waking:
                StatusTitle = $"Waking Up ({update.Attempt}/{MaxAttempts})";
                ProgressPercent = Math.Min(75, Math.Max(8, (double)update.Attempt / MaxAttempts * 70));
                break;
            case DevicePowerState.Booting:
                StatusTitle = "Booting Windows Services...";
                ProgressPercent = 85;
                break;
            case DevicePowerState.TurnedOn:
                StatusTitle = "Turned On";
                ProgressPercent = 100;
                break;
            case DevicePowerState.Failed:
                StatusTitle = "Wake Failed";
                ProgressPercent = 0;
                break;
        }
    }

    private void CancelWake()
    {
        _wakeCts?.Cancel();
    }

    private void OpenNetworkFiles()
    {
        ActionErrorMessage = null;
        try
        {
            _launcherService.OpenNetworkFiles(_config, _latestProbe?.ResolvedIp);
            AppendLog(new WakeAttemptLog(DateTimeOffset.Now, "INFO", $"Opened File Explorer to {_config.UncPath}."));
        }
        catch (Exception ex)
        {
            ActionErrorMessage = $"Could not open {_config.UncPath}: {ex.Message}";
            AppendLog(new WakeAttemptLog(DateTimeOffset.Now, "ERROR", ActionErrorMessage));
        }
    }

    private void OpenRemoteConnection()
    {
        ActionErrorMessage = null;
        try
        {
            _launcherService.OpenRemoteDesktop(_config, _latestProbe?.ResolvedIp);
            AppendLog(new WakeAttemptLog(DateTimeOffset.Now, "INFO", $"Launched Remote Desktop for {_config.RemoteTarget}."));
        }
        catch (Exception ex)
        {
            ActionErrorMessage = $"Could not launch Remote Connection: {ex.Message}";
            AppendLog(new WakeAttemptLog(DateTimeOffset.Now, "ERROR", ActionErrorMessage));
        }
    }

    public async Task ShutdownAsync()
    {
        ActionErrorMessage = null;

        var force = false;
        if (ConfirmShutdownPrompt is not null)
        {
            var confirmation = ConfirmShutdownPrompt(_config.Hostname);
            if (!confirmation.Confirmed)
            {
                return;
            }
            force = confirmation.Force;
        }

        PowerState = DevicePowerState.ShuttingDown;
        StatusTitle = "Shutting Down...";
        StatusSubtitle = $"Sending shutdown request to {_config.Hostname}...";
        AppendLog(new WakeAttemptLog(DateTimeOffset.Now, "INFO", $"Sending remote shutdown request ({_config.ShutdownMode}) to {_config.Hostname}..."));

        var result = await _shutdownService.SendShutdownAsync(_config, _latestProbe?.ResolvedIp, force).ConfigureAwait(false);
        if (!result.Success)
        {
            RunOnUiThread(() =>
            {
                ActionErrorMessage = result.Message;
                AppendLog(new WakeAttemptLog(DateTimeOffset.Now, "ERROR", result.Message));
                PowerState = DevicePowerState.TurnedOn;
                StatusTitle = "Turned On";
                StatusSubtitle = "Shutdown command failed — see error message above.";
            });
            return;
        }

        RunOnUiThread(() =>
        {
            StatusSubtitle = "Shutdown initiated. Waiting for PC to power off...";
            AppendLog(new WakeAttemptLog(DateTimeOffset.Now, "INFO", result.Message));
        });

        // Poll up to 45 seconds for the PC to go offline
        var deadline = DateTimeOffset.UtcNow.AddSeconds(45);
        while (DateTimeOffset.UtcNow < deadline)
        {
            await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            var probe = await _probeService.ProbeAsync(_config).ConfigureAwait(false);
            if (!probe.IsNetworkReachable)
            {
                RunOnUiThread(() =>
                {
                    ApplyProbeSnapshot(probe);
                    AppendLog(new WakeAttemptLog(DateTimeOffset.Now, "INFO", $"{_config.Hostname} is now offline."));
                    WakeCompletedNotificationRequested?.Invoke(
                        $"{DeviceDisplayName} is Offline",
                        "Remote shutdown completed.");
                });
                return;
            }
        }

        await RefreshProbeAsync().ConfigureAwait(false);
    }

    private void OpenCredentialManager()
    {
        try
        {
            _launcherService.OpenCredentialManager();
        }
        catch (Exception ex)
        {
            ActionErrorMessage = $"Could not open Windows Credential Manager: {ex.Message}";
        }
    }

    private void AppendLog(WakeAttemptLog entry)
    {
        Logs.Insert(0, entry.Formatted);
        while (Logs.Count > 150)
        {
            Logs.RemoveAt(Logs.Count - 1);
        }
    }

    private static void RunOnUiThread(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            dispatcher.Invoke(action);
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    public void Dispose()
    {
        _wakeCts?.Cancel();
        _wakeCts?.Dispose();
        _monitorCts?.Cancel();
        _monitorCts?.Dispose();
    }
}
