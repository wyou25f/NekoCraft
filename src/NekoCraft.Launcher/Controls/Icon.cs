using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace NekoCraft.Launcher.Controls;

/// <summary>
/// Векторная иконка в стиле Lucide (24×24, stroke 1.75, round caps/joins).
/// Наследует Foreground от родителя, поэтому цвет автоматически следует за кнопкой/текстом.
/// </summary>
public sealed class Icon : Control
{
    public static readonly StyledProperty<string> GlyphProperty =
        AvaloniaProperty.Register<Icon, string>(nameof(Glyph), string.Empty);

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<Icon>();

    public static readonly StyledProperty<double> StrokeWidthProperty =
        AvaloniaProperty.Register<Icon, double>(nameof(StrokeWidth), 2.0);

    private static readonly IBrush MsRed = new SolidColorBrush(Color.Parse("#F25022"));
    private static readonly IBrush MsGreen = new SolidColorBrush(Color.Parse("#7FBA00"));
    private static readonly IBrush MsBlue = new SolidColorBrush(Color.Parse("#00A4EF"));
    private static readonly IBrush MsYellow = new SolidColorBrush(Color.Parse("#FFB900"));

    static Icon()
    {
        AffectsRender<Icon>(GlyphProperty, ForegroundProperty, StrokeWidthProperty);
    }

    public Icon()
    {
        Width = 18;
        Height = 18;
        IsHitTestVisible = false;
        Focusable = false;
    }

    public string Glyph
    {
        get => GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public double StrokeWidth
    {
        get => GetValue(StrokeWidthProperty);
        set => SetValue(StrokeWidthProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0) return;

        if (string.Equals(Glyph, "microsoft", StringComparison.OrdinalIgnoreCase))
        {
            // Официальный четырёхцветный логотип Microsoft.
            var s = Math.Min(w, h);
            var gap = s * 0.09;
            var cell = (s - gap) / 2;
            var ox = (w - s) / 2;
            var oy = (h - s) / 2;
            context.FillRectangle(MsRed, new Rect(ox, oy, cell, cell));
            context.FillRectangle(MsGreen, new Rect(ox + cell + gap, oy, cell, cell));
            context.FillRectangle(MsBlue, new Rect(ox, oy + cell + gap, cell, cell));
            context.FillRectangle(MsYellow, new Rect(ox + cell + gap, oy + cell + gap, cell, cell));
            return;
        }

        var geometry = IconData.Get(Glyph);
        if (geometry is null) return;

        var scale = Math.Min(w, h) / 24.0;
        var dx = (w - 24 * scale) / 2;
        var dy = (h - 24 * scale) / 2;
        var brush = Foreground ?? Brushes.White;
        var pen = new Pen(brush, StrokeWidth, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        var fill = IconPackData.Filled.Contains(Glyph) ? brush : null;
        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(dx, dy)))
        {
            context.DrawGeometry(fill, pen, geometry);
        }
    }
}

/// <summary>Набор стандартизированных иконок (адаптированные пути Lucide Icons, лицензия ISC).</summary>
public static class IconData
{
    private static readonly Dictionary<string, string> Paths = new(StringComparer.OrdinalIgnoreCase)
    {
        ["home"] = "M3 9.5 12 3l9 6.5V20a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 3 20Z M9 21.5V13h6v8.5",
        ["package"] = "M11 21.7a2 2 0 0 0 2 0l7-4A2 2 0 0 0 21 16V8a2 2 0 0 0-1-1.7l-7-4a2 2 0 0 0-2 0l-7 4A2 2 0 0 0 3 8v8a2 2 0 0 0 1 1.7Z M12 22V12 M3.3 7 12 12l8.7-5 M7.5 4.3l9 5.1",
        ["shirt"] = "M20.4 3.5 16 2a4 4 0 0 1-8 0L3.6 3.5a2 2 0 0 0-1.3 2.2l.6 3.5a1 1 0 0 0 1 .8H6v11a2 2 0 0 0 2 2h8a2 2 0 0 0 2-2V10h2.1a1 1 0 0 0 1-.8l.6-3.5a2 2 0 0 0-1.3-2.2Z",
        ["layers"] = "M12.8 2.2a2 2 0 0 0-1.7 0L2.6 6.1a1 1 0 0 0 0 1.8l8.6 3.9a2 2 0 0 0 1.7 0l8.6-3.9a1 1 0 0 0 0-1.8Z M22 17.6l-9.2 4.2a2 2 0 0 1-1.7 0L2 17.6 M22 12.6l-9.2 4.2a2 2 0 0 1-1.7 0L2 12.6",
        ["user"] = "M19 21v-2a4 4 0 0 0-4-4H9a4 4 0 0 0-4 4v2 M16 7a4 4 0 1 1-8 0 4 4 0 0 1 8 0Z",
        ["users"] = "M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2 M13 7a4 4 0 1 1-8 0 4 4 0 0 1 8 0Z M22 21v-2a4 4 0 0 0-3-3.87 M16 3.1a4 4 0 0 1 0 7.8",
        ["globe"] = "M22 12a10 10 0 1 1-20 0 10 10 0 0 1 20 0Z M2 12h20 M12 2a15.3 15.3 0 0 1 4 10 15.3 15.3 0 0 1-4 10 15.3 15.3 0 0 1-4-10 15.3 15.3 0 0 1 4-10Z",
        ["terminal"] = "m4 17 6-5-6-5 M12 19h8",
        ["settings"] = "M12.2 2h-.4a2 2 0 0 0-2 2v.2a2 2 0 0 1-1 1.7l-.4.2a2 2 0 0 1-2 0l-.2-.1a2 2 0 0 0-2.7.8l-.2.4a2 2 0 0 0 .7 2.7l.2.1a2 2 0 0 1 1 1.7v.5a2 2 0 0 1-1 1.7l-.2.1a2 2 0 0 0-.7 2.7l.2.4a2 2 0 0 0 2.7.7l.2-.1a2 2 0 0 1 2 0l.4.2a2 2 0 0 1 1 1.8V20a2 2 0 0 0 2 2h.4a2 2 0 0 0 2-2v-.2a2 2 0 0 1 1-1.8l.4-.2a2 2 0 0 1 2 0l.2.1a2 2 0 0 0 2.7-.7l.2-.4a2 2 0 0 0-.7-2.7l-.2-.1a2 2 0 0 1-1-1.7v-.5a2 2 0 0 1 1-1.7l.2-.1a2 2 0 0 0 .7-2.7l-.2-.4a2 2 0 0 0-2.7-.7l-.2.1a2 2 0 0 1-2 0l-.4-.2a2 2 0 0 1-1-1.7V4a2 2 0 0 0-2-2Z M15 12a3 3 0 1 1-6 0 3 3 0 0 1 6 0Z",
        ["chevrons-up-down"] = "m7 15 5 5 5-5 M7 9l5-5 5 5",
        ["chevron-down"] = "m6 9 6 6 6-6",
        ["chevron-right"] = "m9 18 6-6-6-6",
        ["minus"] = "M5 12h14",
        ["square"] = "M5 3h14a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2Z",
        ["copy"] = "M10 8h10a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2H10a2 2 0 0 1-2-2V10a2 2 0 0 1 2-2Z M4 16a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2h10a2 2 0 0 1 2 2",
        ["x"] = "M18 6 6 18 M6 6l12 12",
        ["folder"] = "M20 20a2 2 0 0 0 2-2V8a2 2 0 0 0-2-2h-7.9a2 2 0 0 1-1.7-.9L9.6 3.9A2 2 0 0 0 7.9 3H4a2 2 0 0 0-2 2v13a2 2 0 0 0 2 2Z",
        ["download"] = "M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4 M7 10l5 5 5-5 M12 15V3",
        ["upload"] = "M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4 M17 8l-5-5-5 5 M12 3v12",
        ["plus"] = "M5 12h14 M12 5v14",
        ["refresh"] = "M3 12a9 9 0 0 1 9-9 9.8 9.8 0 0 1 6.7 2.7L21 8 M21 3v5h-5 M21 12a9 9 0 0 1-9 9 9.8 9.8 0 0 1-6.7-2.7L3 16 M8 16H3v5",
        ["trash"] = "M3 6h18 M19 6v14a2 2 0 0 1-2 2H7a2 2 0 0 1-2-2V6 M8 6V4a2 2 0 0 1 2-2h4a2 2 0 0 1 2 2v2 M10 11v6 M14 11v6",
        ["edit"] = "M12 20h9 M16.5 3.5a2.1 2.1 0 0 1 3 3L7 19l-4 1 1-4Z",
        ["check"] = "M20 6 9 17l-5-5",
        ["external-link"] = "M15 3h6v6 M10 14 21 3 M18 13v6a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h6",
        ["info"] = "M22 12a10 10 0 1 1-20 0 10 10 0 0 1 20 0Z M12 16v-4 M12 8h.01",
        ["alert-triangle"] = "M21.7 18 13.7 4a2 2 0 0 0-3.4 0l-8 14A2 2 0 0 0 4 21h16a2 2 0 0 0 1.7-3Z M12 9v4 M12 17h.01",
        ["cpu"] = "M6 4h12a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2Z M11 9h2a2 2 0 0 1 2 2v2a2 2 0 0 1-2 2h-2a2 2 0 0 1-2-2v-2a2 2 0 0 1 2-2Z M15 2v2 M15 20v2 M2 15h2 M2 9h2 M20 15h2 M20 9h2 M9 2v2 M9 20v2",
        ["sparkles"] = "m12 3 1.9 5.1L19 10l-5.1 1.9L12 17l-1.9-5.1L5 10l5.1-1.9Z M19 15l.9 2.1L22 18l-2.1.9L19 21l-.9-2.1L16 18l2.1-.9Z M5 3l.6 1.4L7 5l-1.4.6L5 7l-.6-1.4L3 5l1.4-.6Z",
        ["zap"] = "M13 2 3 14h9l-1 8 10-12h-9Z",
        ["search"] = "M19 11a8 8 0 1 1-16 0 8 8 0 0 1 16 0Z M21 21l-4.3-4.3",
        ["play"] = "m6 3 14 9-14 9Z",
        ["key"] = "M20.5 3.5a5.7 5.7 0 0 0-8 8L3 21v0h4l1.5-1.5L10 21l1.5-1.5L10 18l2-2 1.5 1.5L15 16l-1.5-1.5 2-2a5.7 5.7 0 0 0 8-8l-3.5 3.5-2.5-2.5Z",
        ["shield"] = "M20 13c0 5-3.5 7.5-7.7 9a1 1 0 0 1-.6 0C7.5 20.5 4 18 4 13V6a1 1 0 0 1 1-1c2 0 4.5-1.2 6.2-2.7a1 1 0 0 1 1.6 0C14.5 3.8 17 5 19 5a1 1 0 0 1 1 1Z",
        ["shield-check"] = "M20 13c0 5-3.5 7.5-7.7 9a1 1 0 0 1-.6 0C7.5 20.5 4 18 4 13V6a1 1 0 0 1 1-1c2 0 4.5-1.2 6.2-2.7a1 1 0 0 1 1.6 0C14.5 3.8 17 5 19 5a1 1 0 0 1 1 1Z m-13-1 4 4 8-8",
        ["log-in"] = "M15 3h4a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2h-4 M10 17l5-5-5-5 M15 12H3",
        ["log-out"] = "M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4 M16 17l5-5-5-5 M21 12H9",
        ["eye"] = "M2.1 12a10.7 10.7 0 0 1 19.8 0 10.7 10.7 0 0 1-19.8 0Z M15 12a3 3 0 1 1-6 0 3 3 0 0 1 6 0Z",
        ["eye-off"] = "M9.9 4.2A10.9 10.9 0 0 1 12 4c7 0 10 8 10 8a17 17 0 0 1-2.2 3.2 M6.6 6.6A17 17 0 0 0 2 12s3 8 10 8a10.4 10.4 0 0 0 5.4-1.4 M14.1 14.1a3 3 0 1 1-4.2-4.2 M2 2l20 20",
        ["rocket"] = "M4.5 16.5c-1.5 1.3-2 5-2 5s3.7-.5 5-2c.7-.8.7-2 0-2.8a2 2 0 0 0-3 0Z M12 15l-3-3a22 22 0 0 1 2-3.9A12.9 12.9 0 0 1 22 2c0 2.7-.8 7.5-6 11a22.4 22.4 0 0 1-4 2Z M9 12H4s.5-3 2-4c1.6-1 5 0 5 0 M12 15v5s3-.5 4-2c1-1.6 0-5 0-5",
        ["palette"] = "M12 22a10 10 0 1 1 10-10c0 2.5-2 4-4 4h-2a2 2 0 0 0-1.6 3.2c.3.4.6 1 .6 1.6a2 2 0 0 1-2 1.2Z M7.5 10.5h.01 M10.5 6.5h.01 M15.5 6.5h.01 M18.5 10.5h.01",
        ["monitor"] = "M4 3h16a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2Z M8 21h8 M12 17v4",
        ["hard-drive"] = "M22 12H2 M5.5 5h13l3.5 7v5a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2v-5Z M6 16h.01 M10 16h.01",
        ["gamepad"] = "M6 11h4 M8 9v4 M15 12h.01 M18 10h.01 M17.3 5H6.7a4 4 0 0 0-3.9 3.2L2 15a3 3 0 0 0 5.7 1.6l.9-1.6h6.8l.9 1.6A3 3 0 0 0 22 15l-.8-6.8A4 4 0 0 0 17.3 5Z",
        ["clock"] = "M22 12a10 10 0 1 1-20 0 10 10 0 0 1 20 0Z M12 6v6l4 2",
        ["link"] = "M10 13a5 5 0 0 0 7.5.5l3-3a5 5 0 0 0-7-7l-1.7 1.7 M14 11a5 5 0 0 0-7.5-.5l-3 3a5 5 0 0 0 7 7l1.7-1.7",
        ["lock"] = "M5 11h14a2 2 0 0 1 2 2v7a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-7a2 2 0 0 1 2-2Z M7 11V7a5 5 0 0 1 10 0v4",
        ["mail"] = "M4 4h16a2 2 0 0 1 2 2v12a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2Z m22 7-8.97 5.7a1.94 1.94 0 0 1-2.06 0L2 11",
        ["wifi"] = "M12 20h.01 M2 8.8a15 15 0 0 1 20 0 M5 12.9a10 10 0 0 1 14 0 M8.5 16.4a5 5 0 0 1 7 0",
        ["github"] = "M15 22v-4a4.8 4.8 0 0 0-1-3.5c3 0 6-2 6-5.5.1-1.3-.3-2.6-1-3.5.3-1.2.3-2.5 0-3.7 0 0-1 0-3 1.9a10.3 10.3 0 0 0-5.5 0C8.5 2.8 7.5 2.8 7.5 2.8c-.3 1.2-.3 2.5 0 3.7a5.4 5.4 0 0 0-1 3.6c0 3.4 3 5.4 6 5.4a4.8 4.8 0 0 0-1 3.5v4 M9 18c-4.5 2-5-2-7-2",
        ["heart"] = "M19 14c1.5-1.5 3-3.2 3-5.5A5.5 5.5 0 0 0 16.5 3c-1.8 0-3 .5-4.5 2-1.5-1.5-2.7-2-4.5-2A5.5 5.5 0 0 0 2 8.5c0 2.3 1.5 4 3 5.5l7 7Z",
        ["star"] = "m12 2 3.1 6.3 6.9 1-5 4.9 1.2 6.9L12 17.8 5.8 21.1 7 14.2 2 9.3l6.9-1Z",
        ["sun"] = "M17 12a5 5 0 1 1-10 0 5 5 0 0 1 10 0Z M12 1v2 M12 21v2 M4.2 4.2l1.4 1.4 M18.4 18.4l1.4 1.4 M1 12h2 M21 12h2 M4.2 19.8l1.4-1.4 M18.4 5.6l1.4-1.4",
        ["moon"] = "M12 3a6 6 0 0 0 9 9 9 9 0 1 1-9-9Z",
        ["circle-check"] = "M22 12a10 10 0 1 1-20 0 10 10 0 0 1 20 0Z m-14-1 3 3 6-6",
        ["circle-alert"] = "M22 12a10 10 0 1 1-20 0 10 10 0 0 1 20 0Z M12 8v4 M12 16h.01",
        ["loader"] = "M12 2v4 M12 18v4 M4.9 4.9l2.9 2.9 M16.2 16.2l2.9 2.9 M2 12h4 M18 12h4 M4.9 19.1l2.9-2.9 M16.2 7.8l2.9-2.9",
        ["file-text"] = "M15 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V7Z M14 2v4a2 2 0 0 0 2 2h4 M10 9H8 M16 13H8 M16 17H8",
        ["box"] = "M21 8a2 2 0 0 0-1-1.7l-7-4a2 2 0 0 0-2 0l-7 4A2 2 0 0 0 3 8v8a2 2 0 0 0 1 1.7l7 4a2 2 0 0 0 2 0l7-4A2 2 0 0 0 21 16Z m-18-5 9 5 9-5 M12 22V13.5",
        ["server"] = "M4 2h16a2 2 0 0 1 2 2v4a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2Z M4 14h16a2 2 0 0 1 2 2v4a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2v-4a2 2 0 0 1 2-2Z M6 6h.01 M6 18h.01",
        ["sliders"] = "M4 21v-7 M4 10V3 M12 21v-9 M12 8V3 M20 21v-5 M20 12V3 M1 14h6 M9 8h6 M17 16h6",
        ["grid"] = "M3 3h7v7H3Z M14 3h7v7h-7Z M14 14h7v7h-7Z M3 14h7v7H3Z",
        ["image"] = "M5 3h14a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2Z M8 10a1 1 0 1 1 0-2 1 1 0 0 1 0 2Z M21 15l-5-5L5 21",
        ["send"] = "M22 2 11 13 M22 2l-7 20-4-9-9-4Z",
        ["paintbrush"] = "m14.6 4.6 4.8 4.8 M3 21l1.5-5.5L15.2 4.8a2 2 0 0 1 2.8 0l1.2 1.2a2 2 0 0 1 0 2.8L8.5 19.5Z",
        ["circle-user"] = "M22 12a10 10 0 1 1-20 0 10 10 0 0 1 20 0Z M16 19.5V18a4 4 0 0 0-4-4 4 4 0 0 0-4 4v1.5 M15 8a3 3 0 1 1-6 0 3 3 0 0 1 6 0Z",
        ["circle-help"] = "M22 12a10 10 0 1 1-20 0 10 10 0 0 1 20 0Z M9.1 9a3 3 0 0 1 5.8 1c0 2-3 3-3 3 M12 17h.01",
        ["save"] = "M19 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h11l5 5v11a2 2 0 0 1-2 2Z M17 21v-8H7v8 M7 3v5h8",
        ["rotate-ccw"] = "M3 12a9 9 0 1 0 9-9 9.8 9.8 0 0 0-6.7 2.7L3 8 M3 3v5h5",
        ["arrow-right"] = "M5 12h14 m-6-6 6 6-6 6",
        ["arrow-left"] = "M19 12H5 m6-6-6 6 6 6",
        ["wrench"] = "M14.7 6.3a1 1 0 0 0 0 1.4l1.6 1.6a1 1 0 0 0 1.4 0l3.8-3.8a6 6 0 0 1-7.9 7.9l-6.9 6.9a2.1 2.1 0 0 1-3-3l6.9-6.9a6 6 0 0 1 7.9-7.9Z",
        ["microsoft"] = ""
    };

    private static readonly Dictionary<string, Geometry> Cache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["x"] = "close",
        ["chevron-down"] = "chevron_down",
        ["chevron-right"] = "chevron_right",
        ["chevron-left"] = "chevron_left",
        ["chevron-up"] = "chevron_up",
        ["chevrons-up-down"] = "arrow_up_down",
        ["alert-triangle"] = "warning",
        ["circle-check"] = "check_circle",
        ["circle-alert"] = "error",
        ["external-link"] = "external_link",
        ["log-in"] = "log_in",
        ["log-out"] = "log_out",
        ["eye-off"] = "eye_off",
        ["shield-check"] = "shield_check",
        ["shield-alert"] = "shield_alert",
        ["shield-off"] = "shield_off",
        ["file-text"] = "file_text",
        ["file-code"] = "file_code",
        ["file-archive"] = "file_archive",
        ["hard-drive"] = "hard_drive",
        ["circle-user"] = "user",
        ["circle-help"] = "help",
        ["arrow-right"] = "arrow_right",
        ["arrow-left"] = "arrow_left",
        ["rotate-ccw"] = "rotate_left",
        ["square"] = "window",
        ["alert"] = "warning",
        ["check-circle"] = "check_circle",
        ["x-circle"] = "close_circle",
        ["loader"] = "refresh"
    };

    public static Geometry? Get(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        if (Cache.TryGetValue(name, out var cached)) return cached;
        if (Aliases.TryGetValue(name, out var alias)) name = alias;
        string? data = null;
        if (!IconPackData.Paths.TryGetValue(name, out data) || string.IsNullOrWhiteSpace(data))
        {
            if (!Paths.TryGetValue(name, out data) || string.IsNullOrWhiteSpace(data)) return null;
        }
        try
        {
            var geometry = Geometry.Parse(data);
            Cache[name] = geometry;
            return geometry;
        }
        catch
        {
            return null;
        }
    }
}
