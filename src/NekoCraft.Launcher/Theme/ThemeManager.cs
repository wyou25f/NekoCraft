using System.Windows;
using System.Windows.Media;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Theme;

public static class ThemeManager
{
    private sealed record AccentPalette(
        string Main, string Hover, string Pressed, string Soft, string Ghost,
        string GradientStart, string GradientEnd, string Glow);

    // Спокойные, приглушённые оттенки: без неона и кислотного свечения.
    private static readonly Dictionary<string, AccentPalette> Palettes = new(StringComparer.OrdinalIgnoreCase)
    {
        [AccentNames.Mint] = new(
            "#3F9E6E", "#4DB67F", "#348A5D", "#333F9E6E", "#1F3F9E6E",
            "#42A574", "#389666", "#263F9E6E"),
        [AccentNames.Violet] = new(
            "#8E8AA8", "#9E9AB8", "#7A7692", "#338E8AA8", "#1F8E8AA8",
            "#9A96B4", "#7E7A98", "#268E8AA8"),
        [AccentNames.Coral] = new(
            "#C98274", "#D69084", "#B27063", "#33C98274", "#1FC98274",
            "#D18A7C", "#B57365", "#26C98274"),
        [AccentNames.Aqua] = new(
            "#4E9AA6", "#5EAAB6", "#428690", "#334E9AA6", "#1F4E9AA6",
            "#57A3AF", "#448C98", "#264E9AA6"),
        [AccentNames.Amber] = new(
            "#C99A5B", "#D6A86A", "#B5874D", "#33C99A5B", "#1FC99A5B",
            "#D0A164", "#B58950", "#26C99A5B"),
        [AccentNames.Sky] = new(
            "#5B8FB9", "#6C9EC6", "#4E7DA4", "#335B8FB9", "#1F5B8FB9",
            "#6598C1", "#507FA6", "#265B8FB9")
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
