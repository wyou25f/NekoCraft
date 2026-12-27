using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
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

public partial class CatalogPage : UserControl, IPage
{
    private readonly AppServices _services;
    private readonly ObservableCollection<ProjectCard> _items = new();
    private CatalogSource _source = CatalogSource.Modrinth;
    private CatalogKind _kind = CatalogKind.Mod;
    private int _searchId;
    private bool _ready;
    private long _total;

    public CatalogPage() : this(App.Services) { }

    public CatalogPage(AppServices services)
    {
        _services = services;
        InitializeComponent();
        ResultsList.ItemsSource = _items;
        SortBox.SelectedIndex = 0;
        _ready = true;
        AttachedToVisualTree += (_, _) =>
        {
            if (_items.Count == 0) _ = SearchAsync(true);
        };
    }

    public Task OnActivatedAsync()
    {
        if (_items.Count == 0) return SearchAsync(true);
        return Task.CompletedTask;
    }

    private string SortKey => (SortBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "relevance";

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
}
