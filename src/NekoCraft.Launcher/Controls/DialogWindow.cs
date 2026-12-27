using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Styling;

namespace NekoCraft.Launcher.Controls;

/// <summary>
/// Базовое окно модальных диалогов: без системной рамки, с мягким размытием фона (Acrylic),
/// анимацией появления/закрытия (scale + fade), перетаскиванием за шапку и закрытием по Esc.
/// </summary>
public class DialogWindow : Window
{
    private bool _closing;
    private bool _shown;

    public DialogWindow()
    {
        SystemDecorations = SystemDecorations.None;
        CanResize = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ExtendClientAreaToDecorationsHint = false;
        TransparencyLevelHint = new[]
        {
            WindowTransparencyLevel.AcrylicBlur,
            WindowTransparencyLevel.Blur,
            WindowTransparencyLevel.Transparent
        };
        Background = Brushes.Transparent;
        Opacity = 0;
        RenderTransform = TransformOperations.Parse("scale(0.94) translateY(14px)");
        RenderTransformOrigin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);

        Opened += OnDialogOpened;
        Closing += OnDialogClosing;
    }

    private async void OnDialogOpened(object? sender, EventArgs e)
    {
        if (_shown) return;
        _shown = true;
        var anim = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(220),
            Easing = new CubicEaseOut(),
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame
                {
                    Cue = new Cue(0d),
                    Setters =
                    {
                        new Setter(OpacityProperty, 0d),
                        new Setter(RenderTransformProperty, TransformOperations.Parse("scale(0.94) translateY(14px)"))
                    }
                },
                new KeyFrame
                {
                    Cue = new Cue(1d),
                    Setters =
                    {
                        new Setter(OpacityProperty, 1d),
                        new Setter(RenderTransformProperty, TransformOperations.Parse("scale(1) translateY(0px)"))
                    }
                }
            }
        };
        try { await anim.RunAsync(this); } catch { /* ignored */ }
    }

    private async void OnDialogClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closing) return;
        _closing = true;
        e.Cancel = true;
        var anim = new Animation
        {
            Duration = TimeSpan.FromMilliseconds(130),
            Easing = new CubicEaseIn(),
            FillMode = FillMode.Forward,
            Children =
            {
                new KeyFrame
                {
                    Cue = new Cue(0d),
                    Setters =
                    {
                        new Setter(OpacityProperty, Opacity),
                        new Setter(RenderTransformProperty, RenderTransform ?? TransformOperations.Parse("scale(1)"))
                    }
                },
                new KeyFrame
                {
                    Cue = new Cue(1d),
                    Setters =
                    {
                        new Setter(OpacityProperty, 0d),
                        new Setter(RenderTransformProperty, TransformOperations.Parse("scale(0.96) translateY(8px)"))
                    }
                }
            }
        };
        try { await anim.RunAsync(this); } catch { /* ignored */ }
        Close();
    }

    /// <summary>Перетаскивание диалога за шапку.</summary>
    protected void Header_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        try { BeginMoveDrag(e); } catch { /* ignored */ }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && !e.Handled)
        {
            e.Handled = true;
            Close();
            return;
        }
        base.OnKeyDown(e);
    }
}
