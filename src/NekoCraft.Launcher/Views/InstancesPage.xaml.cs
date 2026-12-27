using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using NekoCraft.Launcher.Dialogs;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Views;

public partial class InstancesPage : UserControl, IPage
{
    private readonly AppServices _services;

    public InstancesPage() : this(App.Services) { }

    public InstancesPage(AppServices services)
    {
        _services = services;
        InitializeComponent();
        InstancesList.ItemsSource = services.Instances.Instances;
        services.Instances.CollectionChanged += OnCollectionChanged;
        UpdateEmpty();
    }

    private void OnCollectionChanged(object? sender, EventArgs e)
        => Dispatcher.UIThread.Post(UpdateEmpty);

    private void UpdateEmpty()
        => EmptyCard.IsVisible = _services.Instances.Instances.Count == 0;

    public async Task OnActivatedAsync()
    {
        UpdateEmpty();
        foreach (var instance in _services.Instances.Instances.ToList())
        {
            try { await _services.Instances.RefreshStatsAsync(instance); }
            catch { /* stats not critical */ }
        }
    }

    private async void Create_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        await CreateInstanceDialog.ShowAsync(owner, _services);
    }

    private async void Settings_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: GameInstance instance } || TopLevel.GetTopLevel(this) is not Window owner) return;
        await InstanceSettingsDialog.ShowAsync(owner, _services, instance);
    }

    private void Folder_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: GameInstance instance }) return;
        _services.Instances.EnsureFolders(instance);
        UIService.OpenFolder(instance.GameRoot);
    }

    private void Play_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: GameInstance instance })
            _ = _services.Launcher.PlayAsync(instance);
    }

    private async void Delete_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: GameInstance instance }) return;
        var ok = await _services.Ui.ConfirmAsync(
            "Удалить сборку?",
            $"Сборка «{instance.Name}» и её папка с модами, мирами и настройками будут удалены безвозвратно.",
            "Удалить");
        if (!ok) return;
        try
        {
            await _services.Instances.DeleteAsync(instance);
            _services.Ui.ShowToast("Сборка удалена", instance.Name, ToastKind.Success);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось удалить сборку", ex.Message, ToastKind.Error);
        }
    }
}
