using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Binding = System.Windows.Data.Binding;

namespace WENSoundLibrary.App.Views.Dialogs;

/// <summary>bool → 物理/显示文本。</summary>
public sealed class BoolToTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? "物理" : "显示";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

/// <summary>冲突原因非空 → 警示红刷。</summary>
public sealed class ConflictToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush Warn = new(System.Windows.Media.Color.FromRgb(0xE0, 0x5C, 0x5C));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is string s && !string.IsNullOrEmpty(s) ? Warn : System.Windows.Media.Brushes.Transparent;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}
public partial class RenameDialog : Window
{
    public RenameDialog()
    {
        InitializeComponent();
    }
}
