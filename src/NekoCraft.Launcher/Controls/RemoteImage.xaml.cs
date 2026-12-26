using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Controls;

public partial class RemoteImage : UserControl
{
    private int _loadToken;

    public static readonly DependencyProperty UrlProperty = DependencyProperty.Register(
        nameof(Url), typeof(string), typeof(RemoteImage),
        new PropertyMetadata(null, (d, _) => ((RemoteImage)d).QueueLoad()));

    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(
        nameof(CornerRadius), typeof(CornerRadius), typeof(RemoteImage),
        new PropertyMetadata(new CornerRadius(12), (d, _) => ((RemoteImage)d).UpdateClip()));

    public static readonly DependencyProperty DecodeWidthProperty = DependencyProperty.Register(
        nameof(DecodeWidth), typeof(int), typeof(RemoteImage), new PropertyMetadata(320));

    public static readonly DependencyProperty FallbackTextProperty = DependencyProperty.Register(
        nameof(FallbackText), typeof(string), typeof(RemoteImage),
        new PropertyMetadata("N", (d, _) => ((RemoteImage)d).FallbackLabel.Text = ((RemoteImage)d).FallbackText));

    public static readonly DependencyProperty FallbackFontSizeProperty = DependencyProperty.Register(
        nameof(FallbackFontSize), typeof(double), typeof(RemoteImage), new PropertyMetadata(24d));

    public RemoteImage()
    {
        InitializeComponent();
        SizeChanged += (_, _) => UpdateClip();
        Loaded += (_, _) => QueueLoad();
    }

    public string? Url
    {
        get => (string?)GetValue(UrlProperty);
        set => SetValue(UrlProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public int DecodeWidth
    {
        get => (int)GetValue(DecodeWidthProperty);
        set => SetValue(DecodeWidthProperty, value);
    }

    public string FallbackText
    {
        get => (string)GetValue(FallbackTextProperty);
        set => SetValue(FallbackTextProperty, value);
    }

    public double FallbackFontSize
    {
        get => (double)GetValue(FallbackFontSizeProperty);
        set => SetValue(FallbackFontSizeProperty, value);
    }

    private async void QueueLoad()
    {
        if (!IsLoaded)
        {
            FallbackLabel.Text = string.IsNullOrEmpty(FallbackText) ? "N" : FallbackText[..1].ToUpperInvariant();
            return;
        }

        var token = ++_loadToken;
        var url = Url;
        if (string.IsNullOrWhiteSpace(url))
        {
            ImageHost.Source = null;
            ImageHost.Opacity = 0;
            FallbackBox.Visibility = Visibility.Visible;
            return;
        }

        ImageHost.Opacity = 0;
        FallbackBox.Visibility = Visibility.Visible;
        var image = await App.Current.Services.Images.GetAsync(url, Math.Max(64, DecodeWidth));
        if (token != _loadToken || !IsLoaded) return;
        if (image is null)
        {
            ImageHost.Source = null;
            return;
        }

        ImageHost.Source = image;
        ImageHost.Opacity = 1;
        FallbackBox.Visibility = Visibility.Collapsed;
    }

    private void UpdateClip()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        var radius = Math.Min(CornerRadius.TopLeft, Math.Min(ActualWidth, ActualHeight) / 2);
        ImageHost.Clip = new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight), radius, radius);
    }
}
