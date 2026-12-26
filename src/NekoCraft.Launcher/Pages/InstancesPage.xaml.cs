using System.Windows;
using System.Windows.Controls;
using NekoCraft.Launcher.Dialogs;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Pages;

public partial class InstancesPage : UserControl
{
    private readonly AppServices _services;
    private bool _syncing;
    private GameInstance? _shown;

    public InstancesPage(AppServices services)
    {
        _services = services;
        InitializeComponent();
        InstanceList.ItemsSource = _services.Instances.Instances;
        _services.Instances.SelectionChanged += (_, _) => SyncFromService();
        _services.Instances.CollectionChanged += (_, _) =>
        {
            UpdateCounts();
            SyncFromService();
        };
        Loaded += (_, _) =>
        {
            UpdateCounts();
            SyncFromService();
            if (_shown is not null) _ = RefreshSelectedAsync(_shown);
        };
        UpdateCounts();
        SyncFromService();
    }

    private void UpdateCounts()
    {
        var count = _services.Instances.Instances.Count;
        InstanceCountText.Text = count.ToString();
        NoInstancesText.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        InstanceList.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (count == 0)
        {
            DetailScroll.Visibility = Visibility.Collapsed;
            EmptyDetail.Visibility = Visibility.Visible;
        }
    }

    private void SyncFromService()
    {
        var selected = _services.Instances.Selected;
        if (selected is null) selected = _services.Instances.Instances.FirstOrDefault();
        if (!ReferenceEquals(InstanceList.SelectedItem, selected))
        {
            _syncing = true;
            InstanceList.SelectedItem = selected;
            _syncing = false;
        }
        ShowInstance(selected);
    }

    private void InstanceList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing) return;
        if (InstanceList.SelectedItem is GameInstance instance)
        {
            _services.Instances.Selected = instance;
            ShowInstance(instance);
        }
    }

    private void ShowInstance(GameInstance? instance)
    {
        _shown = instance;
        if (instance is null)
        {
            DetailScroll.Visibility = Visibility.Collapsed;
            EmptyDetail.Visibility = Visibility.Visible;
            return;
        }

        DetailScroll.Visibility = Visibility.Visible;
        EmptyDetail.Visibility = Visibility.Collapsed;
        DetailPanel.DataContext = instance;
        DetailLaunch.SetIdle("Играть", instance.VersionChip);
        InstallStateText.Text = instance.InstallStateText;
        LoadContent(instance);
        _ = RefreshSelectedAsync(instance);
    }

    private async Task RefreshSelectedAsync(GameInstance instance)
    {
        try
        {
            await _services.Instances.RefreshStatsAsync(instance);
            instance.IsInstalled = _services.Meta.IsBaseVersionDownloaded(instance.MinecraftVersion);
            if (!ReferenceEquals(_shown, instance)) return;
            InstallStateText.Text = instance.InstallStateText;
            LoadContent(instance);
        }
        catch { /* ignored */ }
    }

    private void LoadContent(GameInstance instance)
    {
        var mods = EnumerateFiles(instance.ModsDirectory, "*.jar");
        var packs = EnumerateFiles(instance.ResourcePacksDirectory, "*.zip");
        ModsContentList.ItemsSource = mods.Take(7).ToList();
        PacksContentList.ItemsSource = packs.Take(7).ToList();
        ModsEmptyText.Visibility = mods.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        PacksEmptyText.Visibility = packs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ModsHeaderText.Text = mods.Count == 0 ? "Моды · пусто" : $"Моды · {mods.Count}";
        PacksHeaderText.Text = packs.Count == 0 ? "Ресурспаки · пусто" : $"Ресурспаки · {packs.Count}";
        if (mods.Count > 7) ModsHeaderText.Text += $" (+{mods.Count - 7})";
        if (packs.Count > 7) PacksHeaderText.Text += $" (+{packs.Count - 7})";
    }

    private static List<ContentEntry> EnumerateFiles(string directory, string pattern)
    {
        try
        {
            if (!Directory.Exists(directory)) return new List<ContentEntry>();
            return Directory.EnumerateFiles(directory, pattern)
                .Select(path =>
                {
                    long length = 0;
                    try { length = new FileInfo(path).Length; } catch { /* ignored */ }
                    return new ContentEntry(Path.GetFileName(path), Fmt.Bytes(length));
                })
                .OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        catch
        {
            return new List<ContentEntry>();
        }
    }

    private void CreateInstance_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new CreateInstanceDialog(_services);
        dialog.Completed += (_, created) =>
        {
            if (!created) return;
            UpdateCounts();
            SyncFromService();
        };
        _services.Ui.ShowDialog(dialog, 650);
    }

    private void EditInstance_Click(object sender, RoutedEventArgs e)
    {
        if (_shown is null) return;
        var dialog = new InstanceSettingsDialog(_services, _shown);
        dialog.Completed += (_, saved) =>
        {
            if (!saved) return;
            ShowInstance(_shown);
        };
        _services.Ui.ShowDialog(dialog, 690);
    }

    private void OpenInstanceFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_shown is not null) UIService.OpenFolder(_shown.GameRoot);
    }

    private void OpenLogs_Click(object sender, RoutedEventArgs e)
    {
        if (_shown is not null) UIService.OpenFolder(_shown.LogsDirectory);
    }

    private void OpenInstancesFolder_Click(object sender, RoutedEventArgs e)
        => UIService.OpenFolder(_services.Paths.InstancesRoot);

    private async void DeleteInstance_Click(object sender, RoutedEventArgs e)
    {
        if (_shown is null) return;
        var instance = _shown;
        var ok = await _services.Ui.ConfirmAsync(
            $"Удалить «{instance.Name}»?",
            "Папка сборки со всеми модами, мирами и настройками будет удалена без возможности восстановления.",
            "Удалить сборку");
        if (!ok) return;
        try
        {
            await _services.Instances.DeleteAsync(instance);
            _services.Ui.ShowToast("Сборка удалена", instance.Name, ToastKind.Info);
            UpdateCounts();
            SyncFromService();
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось удалить сборку", ex.Message, ToastKind.Error);
        }
    }

    private void DetailLaunch_PlayRequested(object? sender, EventArgs e)
    {
        if (_shown is not null) _ = _services.Launcher.PlayAsync(_shown);
    }

    private sealed record ContentEntry(string Name, string SizeText);
}
