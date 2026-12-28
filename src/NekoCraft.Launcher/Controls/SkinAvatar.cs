using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace NekoCraft.Launcher.Controls;

/// <summary>
/// Плоский предпросмотр персонажа Minecraft спереди: голова, корпус, руки, ноги,
/// оверлеи и плащ. Поддерживает Classic/Slim, современный формат 64×64 и legacy 64×32.
/// </summary>
public sealed class SkinAvatar : Control
{
    public static readonly StyledProperty<IImage?> SourceProperty =
        AvaloniaProperty.Register<SkinAvatar, IImage?>(nameof(Source));

    public static readonly StyledProperty<IImage?> CapeProperty =
        AvaloniaProperty.Register<SkinAvatar, IImage?>(nameof(Cape));

    public static readonly StyledProperty<bool> IsSlimProperty =
        AvaloniaProperty.Register<SkinAvatar, bool>(nameof(IsSlim));

    public static readonly StyledProperty<bool> ShowCapeProperty =
        AvaloniaProperty.Register<SkinAvatar, bool>(nameof(ShowCape));

    static SkinAvatar()
    {
        AffectsRender<SkinAvatar>(SourceProperty, CapeProperty, IsSlimProperty, ShowCapeProperty);
    }

    public SkinAvatar()
    {
        ClipToBounds = true;
        IsHitTestVisible = false;
        RenderOptions.SetBitmapInterpolationMode(this, BitmapInterpolationMode.None);
    }

    public IImage? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public IImage? Cape
    {
        get => GetValue(CapeProperty);
        set => SetValue(CapeProperty, value);
    }

    public bool IsSlim
    {
        get => GetValue(IsSlimProperty);
        set => SetValue(IsSlimProperty, value);
    }

    public bool ShowCape
    {
        get => GetValue(ShowCapeProperty);
        set => SetValue(ShowCapeProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var skin = Source;
        if (skin is null) return;
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0) return;

        var size = skin.Size;
        if (size.Width < 1 || size.Height < 1) return;

        var legacy = size.Height * 2 <= size.Width;
        var k = size.Width / 64.0;
        var slim = IsSlim && !legacy;
        var modelWidth = slim ? 14.0 : 16.0;
        var unit = Math.Min(w / (modelWidth + 2), h / 35.0);
        var top = (h - 32 * unit) / 2.0;
        var cx = w / 2.0;

        void Part(double sx, double sy, double sw, double sh, double dx, double dy, double dw, double dh)
        {
            var src = new Rect(sx * k, sy * k, sw * k, sh * k);
            if (src.X < 0 || src.Y < 0 || src.Right > size.Width + 0.01 || src.Bottom > size.Height + 0.01) return;
            var dst = new Rect(cx + dx * unit, top + dy * unit, dw * unit, dh * unit);
            context.DrawImage(skin, src, dst);
        }

        // Плащ рисуется позади персонажа.
        var cape = Cape;
        if (ShowCape && cape is not null)
        {
            var cs = cape.Size;
            if (cs.Width > 0 && cs.Height > 0)
            {
                var dst = new Rect(cx - 5.2 * unit, top + 1.4 * unit, 10.4 * unit, 30.2 * unit);
                context.DrawImage(cape, new Rect(cs), dst);
            }
        }

        if (legacy)
        {
            // Голова и слой шляпы.
            Part(8, 8, 8, 8, -4, 0, 8, 8);
            Part(40, 8, 8, 8, -4, 0, 8, 8);
            // Корпус.
            Part(20, 20, 8, 12, -4, 8, 8, 12);
            // Правая рука и нога.
            Part(44, 20, 4, 12, -8, 8, 4, 12);
            Part(4, 20, 4, 12, -4, 20, 4, 12);
            // Левая рука и нога зеркалятся из правых.
            DrawMirrored(context, skin, size, k, 44, 20, 4, 12, cx, top, unit, 4, 8, 4, 12);
            DrawMirrored(context, skin, size, k, 4, 20, 4, 12, cx, top, unit, 0, 20, 4, 12);
            return;
        }

        var armW = slim ? 3.0 : 4.0;
        // Ноги.
        Part(4, 20, 4, 12, -4, 20, 4, 12);
        Part(4, 36, 4, 12, -4, 20, 4, 12);
        Part(20, 52, 4, 12, 0, 20, 4, 12);
        Part(4, 52, 4, 12, 0, 20, 4, 12);
        // Корпус и куртка.
        Part(20, 20, 8, 12, -4, 8, 8, 12);
        Part(20, 36, 8, 12, -4, 8, 8, 12);
        // Руки и рукава.
        Part(44, 20, armW, 12, -4 - armW, 8, armW, 12);
        Part(44, 36, armW, 12, -4 - armW, 8, armW, 12);
        Part(36, 52, armW, 12, 4, 8, armW, 12);
        Part(52, 52, armW, 12, 4, 8, armW, 12);
        // Голова и шляпа поверх всего.
        Part(8, 8, 8, 8, -4, 0, 8, 8);
        Part(40, 8, 8, 8, -4, 0, 8, 8);
    }

    private static void DrawMirrored(
        DrawingContext context, IImage skin, Size size, double k,
        double sx, double sy, double sw, double sh,
        double cx, double top, double unit,
        double dx, double dy, double dw, double dh)
    {
        var src = new Rect(sx * k, sy * k, sw * k, sh * k);
        if (src.X < 0 || src.Y < 0 || src.Right > size.Width + 0.01 || src.Bottom > size.Height + 0.01) return;
        var center = cx + (dx + dw / 2.0) * unit;
        var dst = new Rect(cx + dx * unit, top + dy * unit, dw * unit, dh * unit);
        using (context.PushTransform(Matrix.CreateScale(-1, 1) * Matrix.CreateTranslation(2 * center, 0)))
        {
            context.DrawImage(skin, src, dst);
        }
    }
}
