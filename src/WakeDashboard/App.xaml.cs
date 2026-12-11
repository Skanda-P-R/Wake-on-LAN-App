using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows;
using WakeDashboard.Core.Models;
using WakeDashboard.Core.Services;
using WakeDashboard.ViewModels;
using WakeDashboard.Views;
using Forms = System.Windows.Forms;

namespace WakeDashboard;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _activateEvent;
    private CancellationTokenSource? _activationListenerCts;
    private MainViewModel? _mainViewModel;
    private MainWindow? _mainWindow;
    private Forms.NotifyIcon? _trayIcon;
    private Icon? _greenIcon;
    private Icon? _amberIcon;
    private Icon? _slateIcon;
    private bool _isExiting;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        const string mutexName = @"Local\WakeDashboard_SingleInstance_Mutex";
        const string eventName = @"Local\WakeDashboard_Activate_Event";

        _singleInstanceMutex = new Mutex(initiallyOwned: true, mutexName, out var createdNew);
        if (!createdNew)
        {
            // Signal the running instance to bring its dashboard to front
            try
            {
                using var existingEvent = EventWaitHandle.OpenExisting(eventName);
                existingEvent.Set();
            }
            catch
            {
                // Ignore if event unavailable
            }
            Shutdown();
            return;
        }

        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, eventName);
        _activationListenerCts = new CancellationTokenSource();
        StartActivationListener(_activationListenerCts.Token);

        var settingsService = new SettingsService();
        var networkInterfaceService = new NetworkInterfaceService();
        var wolSender = new WolSenderService(networkInterfaceService);
        var probeService = new HostProbeService();
        var orchestrator = new WakeOrchestrator(wolSender, probeService);
        var launcherService = new LauncherService();
        var shutdownService = new RemoteShutdownService();

        _mainViewModel = new MainViewModel(
            settingsService,
            networkInterfaceService,
            probeService,
            orchestrator,
            launcherService,
            shutdownService);

        _mainWindow = new MainWindow(_mainViewModel, settingsService, networkInterfaceService);
        _mainWindow.Closing += MainWindow_Closing;

        InitializeTrayIcon();
        _mainViewModel.PropertyChanged += MainViewModel_PropertyChanged;
        _mainViewModel.WakeCompletedNotificationRequested += ShowBalloonNotification;

        _mainViewModel.StartBackgroundMonitoring();

        var startMinimized = e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        if (!startMinimized)
        {
            _mainWindow.Show();
        }
    }

    private void StartActivationListener(CancellationToken ct)
    {
        Task.Run(() =>
        {
            while (!ct.IsCancellationRequested && _activateEvent is not null)
            {
                var signaled = WaitHandle.WaitAny([_activateEvent, ct.WaitHandle]);
                if (signaled == 0)
                {
                    Dispatcher.Invoke(ShowMainWindow);
                }
                else
                {
                    break;
                }
            }
        }, ct);
    }

    private void InitializeTrayIcon()
    {
        _greenIcon = CreateStatusIcon(Color.FromArgb(34, 197, 94));
        _amberIcon = CreateStatusIcon(Color.FromArgb(245, 158, 11));
        _slateIcon = CreateStatusIcon(Color.FromArgb(100, 116, 139));

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Open Dashboard", null, (_, _) => Dispatcher.Invoke(ShowMainWindow));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Turn On PC", null, (_, _) => Dispatcher.Invoke(() => _mainViewModel?.TurnOnCommand.Execute(null)));
        menu.Items.Add("Open File Manager (\\\\windows-pc)", null, (_, _) => Dispatcher.Invoke(() => _mainViewModel?.OpenNetworkFilesCommand.Execute(null)));
        menu.Items.Add("Remote Connection", null, (_, _) => Dispatcher.Invoke(() => _mainViewModel?.OpenRemoteConnectionCommand.Execute(null)));
        menu.Items.Add("Shutdown PC", null, (_, _) => Dispatcher.Invoke(() =>
        {
            ShowMainWindow();
            _mainViewModel?.ShutdownCommand.Execute(null);
        }));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => Dispatcher.Invoke(ExitApplication));

        _trayIcon = new Forms.NotifyIcon
        {
            Icon = _slateIcon,
            Text = "Wake-on-LAN Dashboard",
            ContextMenuStrip = menu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => Dispatcher.Invoke(ShowMainWindow);
    }

    private void MainViewModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_trayIcon is null || _mainViewModel is null)
        {
            return;
        }

        if (e.PropertyName is nameof(MainViewModel.PowerState) or nameof(MainViewModel.StatusTitle))
        {
            _trayIcon.Icon = _mainViewModel.PowerState switch
            {
                DevicePowerState.TurnedOn => _greenIcon,
                DevicePowerState.Waking or DevicePowerState.Booting => _amberIcon,
                _ => _slateIcon
            };

            var tip = $"{_mainViewModel.DeviceDisplayName}: {_mainViewModel.StatusTitle}";
            _trayIcon.Text = tip.Length > 63 ? tip[..63] : tip;
        }
    }

    private void ShowBalloonNotification(string title, string body)
    {
        _trayIcon?.ShowBalloonTip(4000, title, body, Forms.ToolTipIcon.Info);
    }

    private void MainWindow_Closing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (!_isExiting && _mainViewModel?.Config.MinimizeToTray == true)
        {
            e.Cancel = true;
            _mainWindow?.Hide();
            return;
        }

        ExitApplication();
    }

    private void ShowMainWindow()
    {
        if (_mainWindow is null)
        {
            return;
        }

        if (!_mainWindow.IsVisible)
        {
            _mainWindow.Show();
        }

        if (_mainWindow.WindowState == WindowState.Minimized)
        {
            _mainWindow.WindowState = WindowState.Normal;
        }

        _mainWindow.Activate();
    }

    private void ExitApplication()
    {
        if (_isExiting)
        {
            return;
        }

        _isExiting = true;
        _activationListenerCts?.Cancel();
        _mainViewModel?.Dispose();

        if (_trayIcon is not null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
        }

        _greenIcon?.Dispose();
        _amberIcon?.Dispose();
        _slateIcon?.Dispose();
        _activateEvent?.Dispose();
        _singleInstanceMutex?.Dispose();
        Shutdown();
    }

    private static Icon CreateStatusIcon(Color dotColor)
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        using var bgBrush = new SolidBrush(Color.FromArgb(24, 34, 52));
        using var borderPen = new Pen(Color.FromArgb(71, 85, 105), 2f);
        g.FillEllipse(bgBrush, 2, 2, 28, 28);
        g.DrawEllipse(borderPen, 2, 2, 28, 28);

        using var innerBrush = new SolidBrush(dotColor);
        g.FillEllipse(innerBrush, 9, 9, 14, 14);

        var hIcon = bmp.GetHicon();
        try
        {
            using var tempIcon = Icon.FromHandle(hIcon);
            return (Icon)tempIcon.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }
}
