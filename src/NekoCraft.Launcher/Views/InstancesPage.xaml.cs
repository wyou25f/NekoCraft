using System.Collections.ObjectModel;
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
    private readonly ObservableCollection<GameInstance> _visible = new();

    public InstancesPage() : this(App.Services) { }

    public InstancesPage(AppServices services)
    {
        _services = services;
        InitializeComponent();
        InstancesList.ItemsSource = _visible;
        services.Instances.CollectionChanged += OnCollectionChanged;
        RefreshFilter();
    }

    private void OnCollectionChanged(object? sender, EventArgs e)
        => Dispatcher.UIThread.Post(RefreshFilter);

    private void Search_TextChanged(object? sender, TextChangedEventArgs e) => RefreshFilter();

    private void RefreshFilter()
    {
        var query = SearchBox?.Text?.Trim() ?? string.Empty;
        var all = _services.Instances.Instances;
        _visible.Clear();
        foreach (var instance in all)
        {
            if (query.Length == 0 || Matches(instance, query))
                _visible.Add(instance);
        }
        UpdateEmpty(all.Count);
    }

    private static bool Matches(GameInstance instance, string query)
    {
        static bool Has(string? value, string q)
            => !string.IsNullOrEmpty(value) && value.Contains(q, StringComparison.OrdinalIgnoreCase);
        return Has(instance.Name, query)
            || Has(instance.LoaderText, query)
            || Has(instance.MinecraftVersion, query)
            || Has(instance.Note, query);
    }

    private void UpdateEmpty(int? total = null)
    {
        var count = total ?? _services.Instances.Instances.Count;
        EmptyCard.IsVisible = count == 0;
        NoResultsCard.IsVisible = count > 0 && _visible.Count == 0;
    }

    public async Task OnActivatedAsync()
    {
        RefreshFilter();
        foreach (var instance in _services.Instances.Instances.ToList())
        {
            try { await _services.Instances.RefreshStatsAsync(instance); }
            catch { /* stats not critical */ }
        }
        RefreshFilter();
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
