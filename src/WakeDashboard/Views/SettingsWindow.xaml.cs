using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using WakeDashboard.Core.Models;
using WakeDashboard.ViewModels;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;

namespace WakeDashboard.Views;

public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _viewModel;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    public SettingsWindow(SettingsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = _viewModel;
        SourceInitialized += SettingsWindow_SourceInitialized;
    }

    public TargetDeviceConfig? SavedConfig { get; private set; }

    private void SettingsWindow_SourceInitialized(object? sender, EventArgs e)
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

    private void ImportJson_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Import Target PC Configuration (windows-pc-config.json)",
            Filter = "JSON Config (*.json)|*.json|All files (*.*)|*.*"
        };

        if (dialog.ShowDialog(this) == true)
        {
            _viewModel.TryImportFile(dialog.FileName);
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.TryBuildValidatedConfig(out var config) && config is not null)
        {
            SavedConfig = config;
            DialogResult = true;
            Close();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
