using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using BiblioFlow.Desktop.Models;

namespace BiblioFlow.Desktop.Controls;

public sealed class ResourceKeyToGeometryConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is string key && !string.IsNullOrWhiteSpace(key))
        {
            return Application.Current?.TryFindResource(key) as Geometry;
        }
        return null;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var flag = value is bool b && b;
        if (Invert) flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is Visibility v && (Invert ? v != Visibility.Visible : v == Visibility.Visible);
}

public sealed class StringNullOrEmptyToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => string.IsNullOrWhiteSpace(value as string) ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class StringEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => string.Equals(value as string, parameter as string, StringComparison.OrdinalIgnoreCase);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class StringEqualsMultiConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values is [string a, string b])
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        return false;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => [Binding.DoNothing, Binding.DoNothing];
}

/// <summary>Visible only when every bound value is <c>true</c>; collapsed otherwise.</summary>
public sealed class AllTrueToVisibilityConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
        => values.Length > 0 && values.All(value => value is true) ? Visibility.Visible : Visibility.Collapsed;

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture)
        => targetTypes.Select(_ => Binding.DoNothing).ToArray();
}

public sealed class KpiAccentToBrushConverter : IValueConverter
{
    public bool IsBackground { get; set; }

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not KpiAccent accent) return Brushes.Transparent;

        var key = (accent, IsBackground) switch
        {
            (KpiAccent.Primary, false) => "PrimaryBrush",
            (KpiAccent.Primary, true) => "PrimarySoftBrush",
            (KpiAccent.Success, false) => "SuccessBrush",
            (KpiAccent.Success, true) => "SuccessSoftBrush",
            (KpiAccent.Warning, false) => "WarningBrush",
            (KpiAccent.Warning, true) => "WarningSoftBrush",
            (KpiAccent.Danger, false) => "DangerBrush",
            (KpiAccent.Danger, true) => "DangerSoftBrush",
            (KpiAccent.Info, false) => "InfoBrush",
            (KpiAccent.Info, true) => "InfoSoftBrush",
            (KpiAccent.Neutral, false) => "NeutralBrush",
            (KpiAccent.Neutral, true) => "NeutralSoftBrush",
            _ => "PrimaryBrush"
        };

        return Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class LoanStatusToBrushConverter : IValueConverter
{
    public bool IsBackground { get; set; }

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not LoanVisualStatus status) return Brushes.Transparent;

        var key = (status, IsBackground) switch
        {
            (LoanVisualStatus.Active, false) => "PrimaryBrush",
            (LoanVisualStatus.Active, true) => "PrimarySoftBrush",
            (LoanVisualStatus.DueSoon, false) => "WarningBrush",
            (LoanVisualStatus.DueSoon, true) => "WarningSoftBrush",
            (LoanVisualStatus.Overdue, false) => "DangerBrush",
            (LoanVisualStatus.Overdue, true) => "DangerSoftBrush",
            (LoanVisualStatus.Returned, false) => "SuccessBrush",
            (LoanVisualStatus.Returned, true) => "SuccessSoftBrush",
            _ => "NeutralBrush"
        };

        return Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class NoticeSeverityToBrushConverter : IValueConverter
{
    public bool IsBackground { get; set; }

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not NoticeSeverity severity) return Brushes.Transparent;

        var key = (severity, IsBackground) switch
        {
            (NoticeSeverity.Critical, false) => "DangerBrush",
            (NoticeSeverity.Critical, true) => "DangerSoftBrush",
            (NoticeSeverity.Warning, false) => "WarningBrush",
            (NoticeSeverity.Warning, true) => "WarningSoftBrush",
            (NoticeSeverity.Info, false) => "InfoBrush",
            (NoticeSeverity.Info, true) => "InfoSoftBrush",
            _ => "InfoBrush"
        };

        return Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}
