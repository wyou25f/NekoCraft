using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Controls;

public partial class ToastView : UserControl
{
    private readonly DispatcherTimer _timer;
    private bool _closing;

    public event EventHandler? Closed;

    public ToastView(string title, string message, ToastKind kind)
    {
        InitializeComponent();
        TitleText.Text = title;
        MessageText.Text = message;

        var (brushKey, softKey, iconKey) = kind switch
        {
            ToastKind.Success => ("SuccessBrush", "SuccessSoftBrush", "IconCheckCircle"),
            ToastKind.Warning => ("WarningBrush", "WarningSoftBrush", "IconWarning"),
            ToastKind.Error => ("DangerBrush", "DangerSoftBrush", "IconError"),
            _ => ("InfoBrush", "InfoSoftBrush", "IconInfo")
        };

        var brush = (Brush)FindResource(brushKey);
        IconPath.Fill = brush;
        IconBox.Background = (Brush)FindResource(softKey);
        IconBox.BorderBrush = brush;
        IconBox.BorderThickness = new Thickness(1);
        IconPath.Data = (Geometry)FindResource(iconKey);

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5.5) };
        _timer.Tick += (_, _) => Close();
        MouseEnter += (_, _) => _timer.Stop();
        MouseLeave += (_, _) => _timer.Start();
        Loaded += (_, _) =>
        {
            _timer.Start();
            Opacity = 0;
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            });
        };
    }

    public void Close()
    {
        if (_closing) return;
        _closing = true;
        _timer.Stop();
        var animation = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(200));
        animation.Completed += (_, _) => Closed?.Invoke(this, EventArgs.Empty);
        BeginAnimation(OpacityProperty, animation);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
