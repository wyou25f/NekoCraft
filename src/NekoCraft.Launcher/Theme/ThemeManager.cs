using System.Windows;
using System.Windows.Media;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Theme;

public static class ThemeManager
{
    private sealed record AccentPalette(
        string Main, string Hover, string Pressed, string Soft, string Ghost,
        string GradientStart, string GradientEnd, string Glow);

    private static readonly Dictionary<string, AccentPalette> Palettes = new(StringComparer.OrdinalIgnoreCase)
    {
        [AccentNames.Mint] = new(
            "#46E5A2", "#63F1B5", "#2FCD8B", "#2E46E5A2", "#1646E5A2",
            "#5BEFB1", "#25C9B3", "#4646E5A2"),
        [AccentNames.Violet] = new(
            "#A594FF", "#BCAEFF", "#8472E8", "#2EA594FF", "#16A594FF",
            "#BAADFF", "#7D82F2", "#46A594FF"),
        [AccentNames.Coral] = new(
            "#FF7F8E", "#FF9AA5", "#E95E73", "#2EFF7F8E", "#16FF7F8E",
            "#FFA0A4", "#F26988", "#4CFF7F8E"),
        [AccentNames.Aqua] = new(
            "#4EDBEA", "#70E7F2", "#2BBCCD", "#2E4EDBEA", "#164EDBEA",
            "#70ECF2", "#36BBD8", "#464EDBEA"),
        [AccentNames.Amber] = new(
            "#FFC168", "#FFD28A", "#EBA94F", "#2EFFC168", "#16FFC168",
            "#FFD88F", "#F0A24B", "#46FFC168"),
        [AccentNames.Sky] = new(
            "#6FC3FF", "#8ED2FF", "#56A9E8", "#2E6FC3FF", "#166FC3FF",
            "#8DD3FF", "#5AA9EB", "#466FC3FF")
    };

    /// <summary>1 — плавно, меньше — быстрее, 0 — без анимаций.</summary>
    public static double MotionScale { get; private set; } = 1;

    public static void ApplyMotion(string? level) => MotionScale = MotionLevels.Scale(level);

    public static TimeSpan Duration(int milliseconds)
        => TimeSpan.FromMilliseconds(Math.Max(0, milliseconds * MotionScale));

    public static void ApplyAccent(string? name)
    {
        var palette = Palettes.TryGetValue(name ?? AccentNames.Mint, out var found) ? found : Palettes[AccentNames.Mint];
        var resources = Application.Current?.Resources;
        if (resources is null) return;

        Color Parse(string value) => (Color)ColorConverter.ConvertFromString(value);

        var main = Parse(palette.Main);
        resources["ColorAccent"] = main;
        resources["ColorAccentHover"] = Parse(palette.Hover);
        resources["ColorAccentPressed"] = Parse(palette.Pressed);
        resources["AccentBrush"] = Freeze(new SolidColorBrush(main));
        resources["AccentHoverBrush"] = Freeze(new SolidColorBrush(Parse(palette.Hover)));
        resources["AccentPressedBrush"] = Freeze(new SolidColorBrush(Parse(palette.Pressed)));
        resources["AccentSoftBrush"] = Freeze(new SolidColorBrush(Parse(palette.Soft)));
        resources["AccentGhostBrush"] = Freeze(new SolidColorBrush(Parse(palette.Ghost)));

        var horizontal = new LinearGradientBrush(Parse(palette.GradientStart), Parse(palette.GradientEnd), 0);
        resources["AccentGradientHorizontalBrush"] = Freeze(horizontal);

        var diagonal = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(1, 1),
            GradientStops =
            {
                new GradientStop(Parse(palette.GradientStart), 0),
                new GradientStop(Parse(palette.GradientEnd), 1)
            }
        };
        resources["AccentGradientBrush"] = Freeze(diagonal);

        var glow = new RadialGradientBrush
        {
            GradientOrigin = new Point(0.5, 0.5),
            Center = new Point(0.5, 0.5),
            RadiusX = 0.5,
            RadiusY = 0.5,
            GradientStops =
            {
                new GradientStop(Parse(palette.Glow), 0),
                new GradientStop(Colors.Transparent, 1)
            }
        };
        resources["AccentGlowBrush"] = Freeze(glow);
    }

    private static T Freeze<T>(T value) where T : Freezable
    {
        if (value.CanFreeze) value.Freeze();
        return value;
    }
}
