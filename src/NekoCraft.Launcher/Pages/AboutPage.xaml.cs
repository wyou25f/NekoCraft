using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Pages;

public partial class AboutPage : UserControl
{
    private readonly AppServices _services;
    private bool _loaded;

    public AboutPage(AppServices services)
    {
        _services = services;
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_loaded) return;
        _loaded = true;
        FillSystemInfo();
        await Task.WhenAll(LoadLatestReleaseAsync(), LoadJavaStatusAsync());
    }

    private void FillSystemInfo()
    {
        LauncherVersionText.Text = "NekoCraft " + (typeof(AboutPage).Assembly.GetName().Version?.ToString(3) ?? "0.1.0");
        SystemOsText.Text = RuntimeInformation.OSDescription
            .Replace("Microsoft ", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim();
        SystemRamText.Text = $"{HardwareInfo.GetTotalRamMb() / 1024d:0.#} ГБ · {Environment.ProcessorCount} ядер";
        SystemDotNetText.Text = $".NET {Environment.Version}";
        DataPathText.Text = _services.Paths.Root;
    }

    private async Task LoadLatestReleaseAsync()
    {
        try
        {
            var manifest = await _services.Meta.GetManifestAsync();
            if (!IsLoaded) return;
            LatestReleaseText.Text = manifest.Latest.Release;
            VersionsCountText.Text = $"{manifest.Versions.Count} версий";
            var release = manifest.Versions.FirstOrDefault(v =>
                string.Equals(v.Id, manifest.Latest.Release, StringComparison.OrdinalIgnoreCase));
            if (release is not null)
                LatestDateText.Text = "вышла " + Fmt.Date(release.ReleaseTime.ToLocalTime());
            JavaRequirementText.Text = $"Java {RequiredJava(manifest.Latest.Release)}+";
        }
        catch
        {
            if (!IsLoaded) return;
            LatestReleaseText.Text = "26.4";
            LatestDateText.Text = "последний релиз";
            JavaRequirementText.Text = "Java 25+";
            VersionsCountText.Text = "список недоступен";
        }
    }

    private async Task LoadJavaStatusAsync()
    {
        try
        {
            var runtimes = await _services.Java.DetectAsync();
            if (!IsLoaded) return;
            if (runtimes.Count == 0)
            {
                SystemJavaText.Text = "не найдена";
                return;
            }

            var best = runtimes.OrderByDescending(r => r.MajorVersion).First();
            SystemJavaText.Text = runtimes.Count > 1
                ? $"{best.DisplayName} +{runtimes.Count - 1}"
                : best.DisplayName;
        }
        catch
        {
            if (IsLoaded) SystemJavaText.Text = "не проверена";
        }
    }

    private static int RequiredJava(string version)
    {
        if (version.StartsWith("26.", StringComparison.OrdinalIgnoreCase)) return 25;
        if (!version.StartsWith("1.", StringComparison.OrdinalIgnoreCase)) return 21;

        var parts = version.Split('.');
        if (parts.Length < 2 || !int.TryParse(parts[1], out var minor)) return 21;
        if (minor >= 21) return 21;
        if (minor == 20)
        {
            var patch = parts.Length > 2 && int.TryParse(parts[2], out var p) ? p : 0;
            return patch >= 5 ? 21 : 17;
        }
        if (minor >= 18) return 17;
        if (minor == 17) return 16;
        return 8;
    }

    private void OpenMinecraft_Click(object sender, RoutedEventArgs e)
        => UIService.OpenUrl("https://www.minecraft.net/");

    private void OpenWiki_Click(object sender, RoutedEventArgs e)
        => UIService.OpenUrl("https://minecraft.wiki/");

    private void OpenSettings_Click(object sender, RoutedEventArgs e) => _services.Ui.Navigate("settings");

    private void OpenLink_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string url }) UIService.OpenUrl(url);
    }

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
        => UIService.OpenFolder(_services.Paths.Root);

    private void OpenInstancesFolder_Click(object sender, RoutedEventArgs e)
        => UIService.OpenFolder(_services.Paths.InstancesRoot);

    private void OpenLogsFolder_Click(object sender, RoutedEventArgs e)
        => UIService.OpenFolder(_services.Paths.LogsRoot);
}
