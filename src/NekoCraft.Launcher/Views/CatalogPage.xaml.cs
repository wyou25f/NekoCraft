using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NekoCraft.Launcher.Dialogs;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Views;

public sealed partial class ProjectCard : ObservableObject
{
    public ModrinthProject Project { get; }
    [ObservableProperty] private Bitmap? _icon;

    public ProjectCard(ModrinthProject project) => Project = project;

    public string DownloadsLabel => Project.Downloads > 0 ? $"{Project.DownloadsText} загрузок" : Project.SourceName;
}

public sealed class InstalledInstanceOption
{
    public GameInstance Instance { get; }

    public InstalledInstanceOption(GameInstance instance) => Instance = instance;

    public override string ToString() => $"{Instance.Name} · {Instance.MinecraftVersion}";
}

public partial class CatalogPage : UserControl, IPage
{
    private readonly AppServices _services;
    private readonly ObservableCollection<ProjectCard> _items = new();
    private readonly ObservableCollection<InstalledItem> _installed = new();
    private readonly List<InstalledItem> _installedAll = new();
    private CatalogSource _source = CatalogSource.Modrinth;
    private CatalogKind _kind = CatalogKind.Mod;
    private int _searchId;
    private bool _ready;
    private long _total;
    private bool _hasSearched;
    private bool _modeInstalled;
    private bool _installedReady;
    private GameInstance? _installedInstance;
    private string _installedFilter = "all";
    private string _installedSearch = string.Empty;

    public CatalogPage() : this(App.Services) { }

    public CatalogPage(AppServices services)
    {
        _services = services;
        InitializeComponent();
        ResultsList.ItemsSource = _items;
        InstalledList.ItemsSource = _installed;
        SortBox.SelectedIndex = 0;
        _ready = true;
        AttachedToVisualTree += (_, _) =>
        {
            if (!_hasSearched) _ = SearchAsync(true);
        };
        _services.Instances.CollectionChanged += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (InstalledPanel.IsVisible || _installedInstance is null) RebuildInstances();
        });
        _services.Instances.SelectionChanged += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (InstalledPanel.IsVisible) RebuildInstances();
        });
    }

    public Task OnActivatedAsync()
    {
        if (_modeInstalled)
        {
            RebuildInstances();
            return Task.CompletedTask;
        }
        if (!_hasSearched) return SearchAsync(true);
        return Task.CompletedTask;
    }

    private string SortKey => (SortBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "relevance";

    // ── Переключение режимов ──────────────────────────────────────────────

    private void Mode_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        var installed = tag == "installed";
        if (installed == _modeInstalled) return;
        ShowMode(installed);
    }

    private void ShowMode(bool installed)
    {
        _modeInstalled = installed;
        OnlinePanel.IsVisible = !installed;
        InstalledPanel.IsVisible = installed;
        OnlineResultsPanel.IsVisible = !installed;
        InstalledResultsPanel.IsVisible = installed;
        CatalogTab.Classes.Set("active", !installed);
        InstalledTab.Classes.Set("active", installed);
        if (installed)
        {
            RebuildInstances();
        }
        else if (!_hasSearched)
        {
            _ = SearchAsync(true);
        }
    }

    // ── Онлайн-каталог ────────────────────────────────────────────────────

    private void QueryBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) _ = SearchAsync(true);
    }

    private void Search_Click(object? sender, RoutedEventArgs e) => _ = SearchAsync(true);
    private void More_Click(object? sender, RoutedEventArgs e) => _ = SearchAsync(false);

    private void Sort_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (_ready) _ = SearchAsync(true);
    }

    private void Source_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } button || !Enum.TryParse<CatalogSource>(tag, out var source)) return;
        _source = source;
        if (button.Parent is Panel panel)
            foreach (var b in panel.Children.OfType<Button>()) b.Classes.Set("active", ReferenceEquals(b, button));
        _ = SearchAsync(true);
    }

    private void Kind_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } button || !Enum.TryParse<CatalogKind>(tag, out var kind)) return;
        _kind = kind;
        if (button.Parent is Panel panel)
            foreach (var b in panel.Children.OfType<Button>()) b.Classes.Set("active", ReferenceEquals(b, button));
        _ = SearchAsync(true);
    }

    private async Task SearchAsync(bool reset)
    {
        var id = ++_searchId;
        _hasSearched = true;
        if (reset)
        {
            _items.Clear();
            _total = 0;
            MoreButton.IsVisible = false;
        }
        var query = QueryBox.Text?.Trim() ?? string.Empty;
        StatusText.Text = "Ищем…";
        try
        {
            var sort = SortKey;
            var offset = _items.Count;
            var request = new ModrinthSearchQuery
            {
                Query = query,
                Kind = _kind,
                Sort = sort == "relevance" ? (query.Length == 0 ? "downloads" : "relevance") : sort,
                Offset = offset,
                Limit = 24
            };

            ModrinthSearchResult result;
            if (_source == CatalogSource.CurseForge)
            {
                if (string.IsNullOrWhiteSpace(_services.CurseForge.ApiKey))
                    throw new InvalidOperationException("Не указан API-ключ CurseForge. Добавьте его в «Настройках».");
                result = await _services.CurseForge.SearchAsync(request);
            }
            else if (_source == CatalogSource.MinecraftInside)
            {
                result = await _services.MinecraftInside.SearchAsync(request);
            }
            else
            {
                result = await _services.Modrinth.SearchAsync(request);
            }

            if (id != _searchId) return;
            _total = result.TotalHits;
            foreach (var project in result.Hits)
            {
                var card = new ProjectCard(project);
                _items.Add(card);
                if (!string.IsNullOrWhiteSpace(project.IconUrl))
                    _ = LoadIconAsync(card, project.IconUrl!, id);
            }

            var loaded = _items.Count;
            var total = Math.Max(_total, loaded);
            var sourceNote = _source == CatalogSource.MinecraftInside
                ? " · Minecraft Inside открывается на сайте для скачивания"
                : string.Empty;
            StatusText.Text = total == 0
                ? "Ничего не нашлось. Попробуйте другой запрос или источник."
                : $"Показано {loaded} из {Fmt.Compact(total)} · {_source.Title()}{sourceNote}";
            MoreButton.IsVisible = loaded < total && _source != CatalogSource.MinecraftInside && result.Hits.Count > 0;
        }
        catch (Exception ex)
        {
            if (id != _searchId) return;
            StatusText.Text = "Не удалось выполнить поиск: " + ex.Message;
        }
    }

    private async Task LoadIconAsync(ProjectCard card, string url, int searchId)
    {
        try
        {
            var bitmap = await _services.Images.GetAsync(url, 128);
            if (searchId == _searchId || _items.Contains(card)) card.Icon = bitmap;
        }
        catch { /* иконка не критична */ }
    }

    private async void Install_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ProjectCard card }) return;
        var project = card.Project;
        if (!project.CanInstall)
        {
            OpenProject(project, _source == CatalogSource.MinecraftInside);
            return;
        }
        var owner = TopLevel.GetTopLevel(this) as Window;
        if (owner is null) return;
        await InstallDialog.ShowAsync(owner, _services, project, _kind, _source);
        if (_modeInstalled) ReloadInstalled();
    }

    private void OpenSite_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ProjectCard card })
            OpenProject(card.Project, false);
    }

    private static void OpenProject(ModrinthProject project, bool forceSite)
    {
        var url = forceSite ? project.ProjectUrl : project.ProjectUrl;
        UIService.OpenUrl(url);
    }

    // ── Установленные в сборку ────────────────────────────────────────────

    private void RebuildInstances()
    {
        _installedReady = false;
        var options = _services.Instances.Instances.Select(i => new InstalledInstanceOption(i)).ToList();
        var previousId = _installedInstance?.Id ?? _services.Instances.Selected?.Id;
        InstalledInstanceCombo.ItemsSource = options;
        var pick = previousId is null
            ? options.FirstOrDefault()
            : options.FirstOrDefault(o => o.Instance.Id == previousId) ?? options.FirstOrDefault();
        InstalledInstanceCombo.SelectedItem = pick;
        _installedInstance = pick?.Instance;
        _installedReady = true;
        ReloadInstalled();
    }

    private void InstalledInstance_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_installedReady) return;
        _installedInstance = (InstalledInstanceCombo.SelectedItem as InstalledInstanceOption)?.Instance;
        ReloadInstalled();
    }

    private void ReloadInstalled()
    {
        _installedAll.Clear();
        if (_installedInstance is not null)
        {
            try
            {
                _installedAll.AddRange(_services.Installed.Scan(_installedInstance));
            }
            catch (Exception ex)
            {
                _services.Ui.ShowToast("Не удалось прочитать содержимое сборки", ex.Message, ToastKind.Error);
            }
        }
        ApplyInstalledFilter();
    }

    /// <summary>Открывает вкладку «Установленные» (используется режимом --shots).</summary>
    public void ShowInstalledTab() => ShowMode(true);

    private void InstalledRefresh_Click(object? sender, RoutedEventArgs e)
    {
        if (_installedInstance is null) return;
        ReloadInstalled();
    }

    private void InstalledSearch_TextChanged(object? sender, TextChangedEventArgs e)
    {
        _installedSearch = InstalledSearchBox.Text?.Trim() ?? string.Empty;
        ApplyInstalledFilter();
    }

    private void InstalledFilter_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } button) return;
        _installedFilter = tag;
        if (button.Parent is Panel panel)
            foreach (var b in panel.Children.OfType<Button>()) b.Classes.Set("active", ReferenceEquals(b, button));
        ApplyInstalledFilter();
    }

    private bool PassesInstalledFilter(InstalledItem item)
    {
        var kindOk = _installedFilter switch
        {
            "mod" => item.Kind == InstalledKind.Mod,
            "shader" => item.Kind == InstalledKind.ShaderPack,
            "resourcepack" => item.Kind == InstalledKind.ResourcePack,
            "disabled" => !item.IsEnabled,
            _ => true
        };
        if (!kindOk) return false;
        if (_installedSearch.Length == 0) return true;
        return item.Name.Contains(_installedSearch, StringComparison.OrdinalIgnoreCase)
            || item.FileName.Contains(_installedSearch, StringComparison.OrdinalIgnoreCase)
            || item.AuthorText.Contains(_installedSearch, StringComparison.OrdinalIgnoreCase)
            || item.VersionText.Contains(_installedSearch, StringComparison.OrdinalIgnoreCase);
    }

    private void ApplyInstalledFilter()
    {
        _installed.Clear();
        var filtered = _installedAll
            .Where(PassesInstalledFilter)
            .OrderByDescending(i => i.IsEnabled)
            .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(i => i.FileName, StringComparer.CurrentCultureIgnoreCase);
        foreach (var item in filtered) _installed.Add(item);

        var enabled = _installedAll.Count(i => i.IsEnabled);
        InstalledSummaryText.Text = $"Активно: {enabled} из {_installedAll.Count}";
        InstalledList.IsVisible = _installed.Count > 0;
        InstalledEmptyCard.IsVisible = _installed.Count == 0;

        if (_installedInstance is null)
        {
            InstalledEmptyTitle.Text = "Нет сборок";
            InstalledEmptyText.Text = "Создайте сборку на вкладке «Сборки» — здесь появится список её модов, шейдеров и ресурспаков.";
        }
        else if (_installedAll.Count == 0)
        {
            InstalledEmptyTitle.Text = "Здесь пока пусто";
            InstalledEmptyText.Text = $"В папках mods, resourcepacks и shaderpacks сборки «{_installedInstance.Name}» пока ничего нет. Установите мод из каталога или добавьте файлы вручную.";
        }
        else
        {
            InstalledEmptyTitle.Text = "Ничего не найдено";
            InstalledEmptyText.Text = "Попробуйте изменить запрос или выбрать другой фильтр.";
        }
    }

    private async void InstalledToggle_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not ToggleSwitch { DataContext: InstalledItem item } toggle) return;
        var want = toggle.IsChecked == true;
        try
        {
            await _services.Installed.SetEnabledAsync(item, want);
            if (_installedInstance is not null)
                await _services.Instances.RefreshStatsAsync(_installedInstance);
            ApplyInstalledFilter();
            _services.Ui.ShowToast(want ? "Включено" : "Отключено", item.Name, want ? ToastKind.Success : ToastKind.Info);
        }
        catch (Exception ex)
        {
            toggle.IsChecked = item.IsEnabled;
            _services.Ui.ShowToast("Не удалось изменить состояние", ex.Message, ToastKind.Error);
        }
    }

    private async void InstalledDelete_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: InstalledItem item }) return;
        var ok = await _services.Ui.ConfirmAsync(
            "Удалить файл из сборки?",
            $"«{item.Name}» ({item.FileName}) будет удалён из папки «{(item.Kind == InstalledKind.Mod ? "mods" : item.Kind == InstalledKind.ShaderPack ? "shaderpacks" : "resourcepacks")}». Отменить это действие нельзя.",
            "Удалить");
        if (!ok) return;
        try
        {
            await _services.Installed.DeleteAsync(item);
            if (_installedInstance is not null)
                await _services.Instances.RefreshStatsAsync(_installedInstance);
            ReloadInstalled();
            _services.Ui.ShowToast("Удалено", item.Name, ToastKind.Success);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось удалить файл", ex.Message, ToastKind.Error);
        }
    }
}
