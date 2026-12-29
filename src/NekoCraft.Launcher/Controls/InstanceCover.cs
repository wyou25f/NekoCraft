using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace NekoCraft.Launcher.Controls;

/// <summary>
/// Обложка сборки: либо загруженная картинка (CoverPath относительно папки сборки),
/// либо один из встроенных градиентных пресетов с инициалами.
/// </summary>
public sealed class InstanceCover : Control
{
    private static readonly (string From, string To, string Ink)[] PresetColors =
    {
        ("#37B368", "#14522F", "#FFFFFF"),
        ("#2B6CB0", "#12304F", "#FFFFFF"),
        ("#D9772B", "#5B2333", "#FFFFFF"),
        ("#8B5CF6", "#2D1B5E", "#FFFFFF"),
        ("#14B8A6", "#0F3D3A", "#FFFFFF"),
        ("#64748B", "#1A202C", "#F3F4F6")
    };

    private static readonly Dictionary<string, (DateTime Stamp, Bitmap? Image)> ImageCache = new(StringComparer.OrdinalIgnoreCase);

    public static readonly StyledProperty<int> CoverPresetProperty =
        AvaloniaProperty.Register<InstanceCover, int>(nameof(CoverPreset));

    public static readonly StyledProperty<string?> CoverPathProperty =
        AvaloniaProperty.Register<InstanceCover, string?>(nameof(CoverPath));

    public static readonly StyledProperty<string?> GameRootProperty =
        AvaloniaProperty.Register<InstanceCover, string?>(nameof(GameRoot));

    public static readonly StyledProperty<string?> InitialsProperty =
        AvaloniaProperty.Register<InstanceCover, string?>(nameof(Initials));

    public static readonly StyledProperty<double> CornerRadiusProperty =
        AvaloniaProperty.Register<InstanceCover, double>(nameof(CornerRadius), 18.0);

    static InstanceCover()
    {
        AffectsRender<InstanceCover>(CoverPresetProperty, CoverPathProperty, GameRootProperty, InitialsProperty, CornerRadiusProperty);
    }

    public InstanceCover()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
    }

    public int CoverPreset
    {
        get => GetValue(CoverPresetProperty);
        set => SetValue(CoverPresetProperty, value);
    }

    public string? CoverPath
    {
        get => GetValue(CoverPathProperty);
        set => SetValue(CoverPathProperty, value);
    }

    public string? GameRoot
    {
        get => GetValue(GameRootProperty);
        set => SetValue(GameRootProperty, value);
    }

    public string? Initials
    {
        get => GetValue(InitialsProperty);
        set => SetValue(InitialsProperty, value);
    }

    public double CornerRadius
    {
        get => GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0) return;

        var radius = Math.Min(CornerRadius, Math.Min(w, h) / 2.0);
        var rect = new Rect(0, 0, w, h);
        var rounded = new RoundedRect(rect, radius);

        var image = LoadImage(ResolveImagePath());
        if (image is not null)
        {
            using (context.PushClip(rounded))
            {
                var iw = image.PixelSize.Width;
                var ih = image.PixelSize.Height;
                if (iw > 0 && ih > 0)
                {
                    var scale = Math.Max(w / iw, h / ih);
                    var dw = iw * scale;
                    var dh = ih * scale;
                    var dst = new Rect((w - dw) / 2.0, (h - dh) / 2.0, dw, dh);
                    context.DrawImage(image, new Rect(0, 0, iw, ih), dst);
                }
            }
            return;
        }

        var preset = Math.Clamp(CoverPreset, 0, PresetColors.Length - 1);
        var (from, to, ink) = PresetColors[preset];
        var fromBrush = new SolidColorBrush(Color.Parse(from));
        var toBrush = new SolidColorBrush(Color.Parse(to));
        var gradient = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(fromBrush.Color, 0),
                new GradientStop(toBrush.Color, 1)
            }
        };
        context.DrawRectangle(gradient, null, rounded);

        var initials = (Initials ?? string.Empty).Trim();
        if (initials.Length == 0) return;
        if (initials.Length > 2) initials = initials[..2];

        var family = Application.Current?.TryFindResource("DisplayFont", out var font) == true && font is FontFamily ff
            ? ff
            : FontFamily.Default;
        var fontSize = Math.Max(10, h * 0.42);
        var text = new FormattedText(
            initials.ToUpperInvariant(),
            CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight,
            new Typeface(family, FontStyle.Normal, FontWeight.Bold),
            fontSize,
            new SolidColorBrush(Color.Parse(ink)));
        var origin = new Point((w - text.Width) / 2.0, (h - text.Height) / 2.0);
        context.DrawText(text, origin);
    }

    private string? ResolveImagePath()
    {
        var path = CoverPath;
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            if (Path.IsPathRooted(path)) return File.Exists(path) ? path : null;
            var root = GameRoot;
            if (string.IsNullOrWhiteSpace(root)) return null;
            var full = Path.Combine(root, path);
            return File.Exists(full) ? full : null;
        }
        catch
        {
            return null;
        }
    }

    private static Bitmap? LoadImage(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            var stamp = File.GetLastWriteTimeUtc(path);
            if (ImageCache.TryGetValue(path, out var cached) && cached.Stamp == stamp)
                return cached.Image;
            Bitmap? bitmap = null;
            try
            {
                bitmap = new Bitmap(path);
            }
            catch
            {
                bitmap = null;
            }
            ImageCache[path] = (stamp, bitmap);
            return bitmap;
        }
        catch
        {
            return null;
        }
    }
}
