using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using WinControl.Core.Models;

namespace WinControl.App.Converters;

internal static class Brushes2
{
    public static SolidColorBrush Make(uint argb)
    {
        var b = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
        b.Freeze();
        return b;
    }

    // Mid-saturation colors readable on both light and dark backgrounds.
    public static readonly SolidColorBrush Green = Make(0xFF2EA043);
    public static readonly SolidColorBrush Amber = Make(0xFFD29922);
    public static readonly SolidColorBrush Red = Make(0xFFE5484D);
    public static readonly SolidColorBrush Blue = Make(0xFF3B8EEA);
    public static readonly SolidColorBrush Purple = Make(0xFF9A6DD7);
    public static readonly SolidColorBrush Gray = Make(0xFF8B8D98);
}

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        (value is true) ^ Invert ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        (value is Visibility.Visible) ^ Invert;
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object parameter, CultureInfo culture)
    {
        // Null, blank strings, empty collections and the number 0 count as "empty" (bind to .Count for live updates).
        var empty = value is null || value is 0 || (value is string s && string.IsNullOrWhiteSpace(s)) || (value is System.Collections.ICollection c && c.Count == 0);
        return empty ^ Invert ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class StateToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is ComponentState s
        ? s.HasFlag(ComponentState.Running) ? Brushes2.Green
        : s.HasFlag(ComponentState.Paused) ? Brushes2.Amber
        : s.HasFlag(ComponentState.StateUnknown) ? Brushes2.Purple
        : s.HasFlag(ComponentState.Disabled) ? Brushes2.Red
        : Brushes2.Gray
        : Brushes2.Gray;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class RiskToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        RiskLevel.Critical => Brushes2.Red,
        RiskLevel.High => Brushes2.Amber,
        RiskLevel.Medium => Brushes2.Blue,
        RiskLevel.Low => Brushes2.Green,
        _ => Brushes2.Gray,
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class ScanStatusToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        ScanStatus.Completed => Brushes2.Green,
        ScanStatus.CompletedWithWarnings => Brushes2.Amber,
        ScanStatus.Scanning => Brushes2.Blue,
        ScanStatus.Failed => Brushes2.Red,
        _ => Brushes2.Gray,
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class ImplementationStatusToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        ImplementationStatus.Implemented => Brushes2.Green,
        ImplementationStatus.Planned => Brushes2.Amber,
        _ => Brushes2.Gray,
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class BytesConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        double bytes = value switch { ulong u => u, long l => l, int i => i, _ => 0 };
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var u2 = 0;
        while (bytes >= 1024 && u2 < units.Length - 1) { bytes /= 1024; u2++; }
        return $"{bytes:0.#} {units[u2]}";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class LocalTimeConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        DateTimeOffset d => d.ToLocalTime().ToString("g", CultureInfo.CurrentCulture),
        _ => "—",
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
