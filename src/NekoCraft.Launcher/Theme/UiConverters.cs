using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Theme;

public static class Converters
{
    public static readonly IValueConverter IconStyleToBrush = new IconStyleToBrushConverter();
    public static readonly IValueConverter LoaderToBrush = new LoaderToBrushConverter();
    public static readonly IValueConverter LoaderToSoftBrush = new LoaderToSoftBrushConverter();
    public static readonly IValueConverter ServerStateToBrush = new ServerStateToBrushConverter();
    public static readonly IValueConverter ServerInitialToBrush = new ServerInitialToBrushConverter();
    public static readonly IValueConverter MemoryToGb = new MemoryToGbConverter();
    public static readonly IValueConverter BoolToVisibility = new BoolToVisibilityConverter();
    public static readonly IValueConverter InverseBoolToVisibility = new InverseBoolToVisibilityConverter();
    public static readonly IValueConverter NotNullToVisibility = new NotNullToVisibilityConverter();
    public static readonly IValueConverter NullToVisibility = new NullToVisibilityConverter();
    public static readonly IValueConverter ConsoleKindToBrush = new ConsoleKindToBrushConverter();

    internal static object? Resource(string key) => Application.Current?.TryFindResource(key);

    internal static Brush Brush(string key) => Resource(key) as Brush ?? Brushes.Transparent;
}

public sealed class IconStyleToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var index = value is int i ? Math.Clamp(i, 0, 4) : 0;
        if (parameter is string p && int.TryParse(p, out var overrideIndex)) index = Math.Clamp(overrideIndex, 0, 4);
        return Converters.Brush("InstanceGradient" + index);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class LoaderToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Converters.Brush(value switch
        {
            LoaderKind.Forge => "LoaderForgeBrush",
            LoaderKind.NeoForge => "LoaderNeoForgeBrush",
            LoaderKind.Fabric => "LoaderFabricBrush",
            LoaderKind.OptiFine => "LoaderOptiFineBrush",
            LoaderKind.ForgeOptiFine => "LoaderComboBrush",
            _ => "LoaderVanillaBrush"
        });

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class LoaderToSoftBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Converters.Brush(value switch
        {
            LoaderKind.Forge => "LoaderForgeSoftBrush",
            LoaderKind.NeoForge => "LoaderNeoForgeSoftBrush",
            LoaderKind.Fabric => "LoaderFabricSoftBrush",
            LoaderKind.OptiFine => "LoaderOptiFineSoftBrush",
            LoaderKind.ForgeOptiFine => "LoaderComboSoftBrush",
            _ => "LoaderVanillaSoftBrush"
        });

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class ServerStateToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Converters.Brush(value switch
        {
            ServerState.Online => "SuccessBrush",
            ServerState.Pinging => "WarningBrush",
            ServerState.Offline => "DangerBrush",
            _ => "TextMutedBrush"
        });

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class ServerInitialToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = value as string ?? string.Empty;
        var hash = 0;
        foreach (var c in text) hash = (hash * 31 + c) & 0x7FFFFFFF;
        return Converters.Brush("InstanceGradient" + (hash % 5));
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class MemoryToGbConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is int mb ? $"{mb / 1024d:0.#} ГБ" : "—";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is Visibility.Visible;
}

public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is Visibility.Collapsed;
}

public sealed class NotNullToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is not null ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is null ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class ConsoleKindToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Converters.Brush(value switch
        {
            ConsoleLineKind.Error => "DangerBrush",
            ConsoleLineKind.Warning => "WarningBrush",
            ConsoleLineKind.System => "AccentBrush",
            _ => "TextSecondaryBrush"
        });

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => Binding.DoNothing;
}
