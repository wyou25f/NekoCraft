using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Theme;

/// <summary>Применяет выбранный акцент к палитре приложения.</summary>
public static class ThemeService
{
    public sealed record Accent(string Name, Color Base, Color Hover, Color Pressed, Color Deep, Color Soft);

    public static readonly IReadOnlyList<Accent> Accents = new[]
    {
        new Accent(AccentNames.Mint, Color.Parse("#2E9E5B"), Color.Parse("#37B368"), Color.Parse("#237D47"), Color.Parse("#1B6B3E"), Color.Parse("#1E2E25")),
        new Accent(AccentNames.Violet, Color.Parse("#7A6FE0"), Color.Parse("#8C82EC"), Color.Parse("#6257C4"), Color.Parse("#463C99"), Color.Parse("#252340")),
        new Accent(AccentNames.Coral, Color.Parse("#D9744F"), Color.Parse("#E78563"), Color.Parse("#B85C3A"), Color.Parse("#8E4529"), Color.Parse("#33221B")),
        new Accent(AccentNames.Aqua, Color.Parse("#2FA3B5"), Color.Parse("#3EB6C8"), Color.Parse("#248595"), Color.Parse("#1A6573"), Color.Parse("#15303A")),
        new Accent(AccentNames.Amber, Color.Parse("#D99B26"), Color.Parse("#E8AC3B"), Color.Parse("#B97F1B"), Color.Parse("#8A5E12"), Color.Parse("#2E2718")),
        new Accent(AccentNames.Sky, Color.Parse("#5B8FB9"), Color.Parse("#6DA0C9"), Color.Parse("#4A78A0"), Color.Parse("#375C7C"), Color.Parse("#1C2B3A"))
    };

    public static Accent Find(string? name)
        => Accents.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)) ?? Accents[0];

    public static Color ColorOf(string? name) => Find(name).Base;

    public static void Apply(string? name)
    {
        var app = Application.Current;
        if (app is null) return;
        var a = Find(name);
        var res = app.Resources;
        res["AccentColor"] = a.Base;
        res["AccentHoverColor"] = a.Hover;
        res["AccentPressedColor"] = a.Pressed;
        res["AccentDeepColor"] = a.Deep;
        res["AccentSoftColor"] = a.Soft;
        res["AccentBrush"] = new SolidColorBrush(a.Base);
        res["AccentHoverBrush"] = new SolidColorBrush(a.Hover);
        res["AccentPressedBrush"] = new SolidColorBrush(a.Pressed);
        res["AccentDeepBrush"] = new SolidColorBrush(a.Deep);
        res["AccentSoftBrush"] = new SolidColorBrush(a.Soft);
    }
}
