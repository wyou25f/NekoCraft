using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NekoCraft.Launcher.Theme;

namespace NekoCraft.Launcher;

public partial class SplashWindow : Window
{
    private readonly ScaleTransform _cardScale = new(0.985, 0.985);
    private bool _closing;

    public SplashWindow()
    {
        InitializeComponent();
        Card.RenderTransformOrigin = new Point(0.5, 0.5);
        Card.RenderTransform = _cardScale;
        Opacity = 0;

        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = ThemeManager.Duration(420);
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        _cardScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.985, 1, duration) { EasingFunction = ease });
        _cardScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.985, 1, duration) { EasingFunction = ease });
        SplashMascot.StartAmbient();
        SetStage("Собираем уют…", 8);
    }

    public void SetStage(string text, double percent)
    {
        if (_closing) return;
        StageText.Text = text;
        var value = Math.Clamp(percent, 0, 100);
        PercentText.Text = $"{(int)Math.Round(value)}%";
        var animation = new DoubleAnimation(value / 100.0, ThemeManager.Duration(420))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        ProgressScale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
    }

    public async Task CloseAnimatedAsync()
    {
        if (_closing) return;
        _closing = true;
        SetStage("Добро пожаловать!", 100);
        var duration = ThemeManager.Duration(340);
        if (duration <= TimeSpan.Zero)
        {
            Close();
            return;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fade = new DoubleAnimation(Opacity, 0, duration) { EasingFunction = ease };
        var shrink = new DoubleAnimation(1, 1.035, duration) { EasingFunction = ease };
        BeginAnimation(OpacityProperty, fade);
        _cardScale.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
        _cardScale.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
        await Task.Delay(duration + TimeSpan.FromMilliseconds(40));
        Close();
    }
}
