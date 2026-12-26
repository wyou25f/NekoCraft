using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NekoCraft.Launcher.Controls;

/// <summary>Лёгкий 2D-превью скина: голова, тело, руки и ноги из настоящей текстуры.</summary>
public sealed class SkinView : FrameworkElement
{
    public static readonly DependencyProperty SkinProperty = DependencyProperty.Register(
        nameof(Skin), typeof(BitmapSource), typeof(SkinView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsSlimProperty = DependencyProperty.Register(
        nameof(IsSlim), typeof(bool), typeof(SkinView),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AnimateProperty = DependencyProperty.Register(
        nameof(Animate), typeof(bool), typeof(SkinView),
        new PropertyMetadata(false));

    public static readonly DependencyProperty ShowShadowProperty = DependencyProperty.Register(
        nameof(ShowShadow), typeof(bool), typeof(SkinView),
        new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty HeadOnlyProperty = DependencyProperty.Register(
        nameof(HeadOnly), typeof(bool), typeof(SkinView),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    private static readonly Brush ShadowBrush = CreateShadowBrush();

    public BitmapSource? Skin
    {
        get => (BitmapSource?)GetValue(SkinProperty);
        set => SetValue(SkinProperty, value);
    }

    public bool IsSlim
    {
        get => (bool)GetValue(IsSlimProperty);
        set => SetValue(IsSlimProperty, value);
    }

    public bool Animate
    {
        get => (bool)GetValue(AnimateProperty);
        set => SetValue(AnimateProperty, value);
    }

    public bool ShowShadow
    {
        get => (bool)GetValue(ShowShadowProperty);
        set => SetValue(ShowShadowProperty, value);
    }

    public bool HeadOnly
    {
        get => (bool)GetValue(HeadOnlyProperty);
        set => SetValue(HeadOnlyProperty, value);
    }

    public SkinView()
    {
        SnapsToDevicePixels = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
        RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var bitmap = Skin;
        if (bitmap is null || ActualWidth <= 1 || ActualHeight <= 1) return;
        if (bitmap.PixelWidth < 64 || bitmap.PixelHeight < 32) return;

        var factor = Math.Max(1, bitmap.PixelWidth / 64);
        var legacy = bitmap.PixelHeight == bitmap.PixelWidth / 2;

        Int32Rect Crop(double x, double y, double w, double h)
            => new((int)Math.Round(x * factor), (int)Math.Round(y * factor),
                (int)Math.Round(w * factor), (int)Math.Round(h * factor));

        void Draw(Int32Rect source, Rect destination, bool mirror = false)
        {
            var brush = new ImageBrush(new CroppedBitmap(bitmap, source))
            {
                Stretch = Stretch.Fill,
                AlignmentX = AlignmentX.Left,
                AlignmentY = AlignmentY.Top
            };
            brush.Freeze();
            if (!mirror)
            {
                dc.DrawRectangle(brush, null, destination);
                return;
            }
            dc.PushTransform(new ScaleTransform(-1, 1, destination.Left + destination.Width / 2, 0));
            dc.DrawRectangle(brush, null, destination);
            dc.Pop();
        }

        if (HeadOnly)
        {
            var size = Math.Min(ActualWidth, ActualHeight);
            var destination = new Rect((ActualWidth - size) / 2, (ActualHeight - size) / 2, size, size);
            Draw(Crop(8, 8, 8, 8), destination);
            Draw(Crop(40, 8, 8, 8), destination);
            return;
        }

        // Персонаж занимает 16x32 «пикселей» Minecraft.
        var scale = Math.Min(ActualWidth / 16.0, ActualHeight / 32.0);
        var bodyWidth = 16 * scale;
        var bodyHeight = 32 * scale;
        var left = (ActualWidth - bodyWidth) / 2;
        var top = (ActualHeight - bodyHeight) / 2;
        if (top < 0) top = 0;

        if (ShowShadow)
        {
            var shadowRect = new Rect(left + bodyWidth * 0.09, top + bodyHeight - 1.2 * scale,
                bodyWidth * 0.82, 2.2 * scale);
            dc.DrawEllipse(ShadowBrush, null, new Point(shadowRect.Left + shadowRect.Width / 2, shadowRect.Top + shadowRect.Height / 2),
                shadowRect.Width / 2, shadowRect.Height / 2);
        }

        Rect Part(double x, double y, double w, double h)
            => new(left + x * scale, top + y * scale, w * scale, h * scale);

        var armWidth = IsSlim ? 3.0 : 4.0;
        var armGap = (4.0 - armWidth) / 2;

        // Руки сзади тела, ноги — под телом.
        Draw(Crop(44, 20, armWidth, 12), Part(0 + armGap, 8, armWidth, 12));
        if (!legacy)
            Draw(Crop(36, 52, armWidth, 12), Part(16 - armWidth - armGap, 8, armWidth, 12), mirror: true);
        else
            Draw(Crop(44, 20, armWidth, 12), Part(16 - armWidth - armGap, 8, armWidth, 12), mirror: true);

        Draw(Crop(4, 20, 4, 12), Part(4, 20, 4, 12));
        if (!legacy)
            Draw(Crop(20, 52, 4, 12), Part(8, 20, 4, 12));
        else
            Draw(Crop(4, 20, 4, 12), Part(8, 20, 4, 12), mirror: true);

        Draw(Crop(20, 20, 8, 12), Part(4, 8, 8, 12));
        Draw(Crop(8, 8, 8, 8), Part(4, 0, 8, 8));
        if (bitmap.PixelHeight >= 64 * factor || legacy)
            Draw(Crop(40, 8, 8, 8), Part(4, 0, 8, 8));
    }

    private static Brush CreateShadowBrush()
    {
        var brush = new RadialGradientBrush
        {
            GradientOrigin = new Point(0.5, 0.5),
            Center = new Point(0.5, 0.5),
            RadiusX = 0.5,
            RadiusY = 0.5
        };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x66, 0, 0, 0), 0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0, 0, 0), 1));
        brush.Freeze();
        return brush;
    }
}
