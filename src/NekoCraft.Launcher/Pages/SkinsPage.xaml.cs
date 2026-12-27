using System.Windows;
using System.Windows.Controls;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Pages;

public partial class SkinsPage : UserControl
{
    public const string ElyByUrl = "https://ely.by/";

    private readonly AppServices _services;

    public SkinsPage(AppServices services)
    {
        _services = services;
        InitializeComponent();
    }

    private void OpenEly_Click(object sender, RoutedEventArgs e)
        => UIService.OpenUrl(ElyByUrl);

    private void OpenProfile_Click(object sender, RoutedEventArgs e)
        => _services.Ui.Navigate("profile");
}
