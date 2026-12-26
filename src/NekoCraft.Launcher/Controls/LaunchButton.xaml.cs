using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Controls;

public partial class LaunchButton : UserControl
{
    private string _idleTitle = "Играть";
    private string _idleSubtitle = "Minecraft";
    private bool _busy;

    public LaunchButton()
    {
        InitializeComponent();
        MouseEnter += (_, _) =>
        {
            if (_busy) return;
            Animate(Shine, 1, 140);
        };
        MouseLeave += (_, _) =>
        {
            Animate(Shine, 0, 220);
            if (!_busy) Plate.Opacity = 1;
        };

        var services = App.Current?.Services;
        if (services is not null)
        {
            services.Downloads.ActiveJobChanged += (_, _) => UpdateFromDownloads();
            services.Downloads.Updated += (_, _) => UpdateFromDownloads();
            services.Launch.GameExited += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                _busy = false;
                ApplyIdle();
            });
            Loaded += (_, _) => UpdateFromDownloads();
        }
    }

    public event EventHandler? PlayRequested;

    public bool IsBusy => _busy;

    public void SetIdle(string title, string subtitle)
    {
        _idleTitle = title;
        _idleSubtitle = subtitle;
        if (!_busy) ApplyIdle();
    }

    private void ApplyIdle()
    {
        TitleText.Text = _idleTitle;
        SubtitleText.Text = _idleSubtitle;
        Progress.Visibility = Visibility.Collapsed;
        Plate.Opacity = 1;
        PlayIcon.Data = (System.Windows.Media.Geometry)FindResource("IconPlay");
    }

    private void UpdateFromDownloads()
    {
        var services = App.Current?.Services;
        if (services is null) return;
        var job = services.Downloads.ActiveJob;
        if (job is null || !string.Equals(job.Title, "Запуск Minecraft", StringComparison.Ordinal) || !job.IsRunning)
        {
            if (_busy)
            {
                _busy = false;
                ApplyIdle();
            }
            return;
        }

        _busy = true;
        TitleText.Text = job.IsIndeterminate ? "Подготавливаем…" : $"Загружаем · {job.PercentText}";
        SubtitleText.Text = job.IsIndeterminate
            ? job.Phase
            : string.IsNullOrWhiteSpace(job.SizeText) ? job.Phase : $"{job.SizeText} · {job.Phase}";
        Progress.Visibility = job.IsIndeterminate ? Visibility.Collapsed : Visibility.Visible;
        Progress.IsIndeterminate = false;
        Progress.Value = job.ProgressValue;
        Plate.Opacity = 0.96;
    }

    private void HitButton_Click(object sender, RoutedEventArgs e) => RequestPlay();

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        RequestPlay();
    }

    private void RequestPlay()
    {
        if (_busy) return;
        PlayRequested?.Invoke(this, EventArgs.Empty);
    }

    private static void Animate(UIElement element, double target, int milliseconds)
    {
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(milliseconds))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        });
    }
}
