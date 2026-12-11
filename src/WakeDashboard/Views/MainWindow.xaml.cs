using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using WakeDashboard.Core.Services;
using WakeDashboard.Services;
using WakeDashboard.ViewModels;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;

namespace WakeDashboard.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly SettingsService _settingsService;
    private readonly INetworkInterfaceService _networkInterfaceService;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public MainWindow(
        MainViewModel viewModel,
        SettingsService settingsService,
        INetworkInterfaceService networkInterfaceService)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _settingsService = settingsService;
        _networkInterfaceService = networkInterfaceService;
        _viewModel.ConfirmShutdownPrompt = host =>
        {
            var res = System.Windows.MessageBox.Show(
                this,
                $"Are you sure you want to shut down {host}?\n\nAny unsaved work on {host} may be lost.",
                "Confirm Remote Shutdown",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);
            return (res == MessageBoxResult.Yes, false);
        };
        DataContext = _viewModel;
        SourceInitialized += MainWindow_SourceInitialized;
    }

    private void MainWindow_SourceInitialized(object? sender, EventArgs e)
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            var dark = 1;
            _ = DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));
        }
        catch
        {
            // Ignore on older Windows builds
        }
    }

    private void OpenSettings_Click(object sender, RoutedEventArgs e)
    {
        var settingsVm = new SettingsViewModel(_viewModel.Config, _settingsService, _networkInterfaceService);
        var dialog = new SettingsWindow(settingsVm)
        {
            Owner = this
        };

        if (dialog.ShowDialog() == true && dialog.SavedConfig is not null)
        {
            StartupRegistrationService.SetStartWithWindows(dialog.SavedConfig.StartWithWindows);
            _viewModel.ApplyUpdatedConfig(dialog.SavedConfig);
        }
    }

    private void ImportConfig_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Import Target PC Configuration (windows-pc-config.json)",
            Filter = "JSON Config (*.json)|*.json|All files (*.*)|*.*"
        };

        if (dialog.ShowDialog(this) == true)
        {
            try
            {
                var merged = _settingsService.ImportFromFile(dialog.FileName, _viewModel.Config);
                _viewModel.ApplyUpdatedConfig(merged);
            }
            catch (Exception ex)
            {
                System.Windows.MessageBox.Show(
                    this,
                    $"Could not import configuration:\n{ex.Message}",
                    "Import Error",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
        }
    }
}
