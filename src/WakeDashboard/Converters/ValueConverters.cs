using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using WakeDashboard.Core.Models;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;

namespace WakeDashboard.Converters;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var flag = value is bool b && b;
        if (parameter is string s && s.Equals("Invert", StringComparison.OrdinalIgnoreCase))
        {
            flag = !flag;
        }
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class StateToAccentBrushConverter : IValueConverter
{
    private static readonly Brush TurnedOnBrush = new SolidColorBrush(Color.FromRgb(34, 197, 94));     // Green
    private static readonly Brush WakingBrush = new SolidColorBrush(Color.FromRgb(245, 158, 11));     // Amber
    private static readonly Brush BootingBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248));    // Sky Blue
    private static readonly Brush ShuttingDownBrush = new SolidColorBrush(Color.FromRgb(249, 115, 22)); // Orange
    private static readonly Brush FailedBrush = new SolidColorBrush(Color.FromRgb(239, 68, 68));      // Red
    private static readonly Brush OfflineBrush = new SolidColorBrush(Color.FromRgb(148, 163, 184));   // Slate

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is DevicePowerState state
            ? state switch
            {
                DevicePowerState.TurnedOn => TurnedOnBrush,
                DevicePowerState.Waking => WakingBrush,
                DevicePowerState.Booting => BootingBrush,
                DevicePowerState.ShuttingDown => ShuttingDownBrush,
                DevicePowerState.Failed => FailedBrush,
                _ => OfflineBrush
            }
            : OfflineBrush;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class BoolToStatusBrushConverter : IValueConverter
{
    private static readonly Brush ReadyBrush = new SolidColorBrush(Color.FromRgb(34, 197, 94));
    private static readonly Brush NotReadyBrush = new SolidColorBrush(Color.FromRgb(100, 116, 139));

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? ReadyBrush : NotReadyBrush;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
