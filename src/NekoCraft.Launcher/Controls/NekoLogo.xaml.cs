using System.Windows;
using System.Windows.Controls;

namespace NekoCraft.Launcher.Controls;

public partial class NekoLogo : UserControl
{
    public static readonly DependencyProperty BoxSizeProperty = DependencyProperty.Register(
        nameof(BoxSize), typeof(double), typeof(NekoLogo), new PropertyMetadata(40d));

    public static readonly DependencyProperty BoxRadiusProperty = DependencyProperty.Register(
        nameof(BoxRadius), typeof(CornerRadius), typeof(NekoLogo), new PropertyMetadata(new CornerRadius(13)));

    public static readonly DependencyProperty InnerMarginProperty = DependencyProperty.Register(
        nameof(InnerMargin), typeof(Thickness), typeof(NekoLogo), new PropertyMetadata(new Thickness(5)));

    public NekoLogo() => InitializeComponent();

    public double BoxSize
    {
        get => (double)GetValue(BoxSizeProperty);
        set => SetValue(BoxSizeProperty, value);
    }

    public CornerRadius BoxRadius
    {
        get => (CornerRadius)GetValue(BoxRadiusProperty);
        set => SetValue(BoxRadiusProperty, value);
    }

    public Thickness InnerMargin
    {
        get => (Thickness)GetValue(InnerMarginProperty);
        set => SetValue(InnerMarginProperty, value);
    }
}
