using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NekoCraft.Launcher.Dialogs;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Pages;

public partial class CatalogPage : UserControl
{
    private readonly AppServices _services;
    private readonly CatalogKind _kind;
    private readonly List<ModrinthProject> _results = new();
    private CancellationTokenSource? _searchCts;
    private bool _initializingFilters;
    private bool _loaded;
    private bool _searching;
    private long _total;
    private CatalogSource _source = CatalogSource.Modrinth;

    public CatalogPage(AppServices services, CatalogKind kind)
    {
        _services = services;
        _kind = kind;
        InitializeComponent();

        var isMod = kind == CatalogKind.Mod;
        PageTitleText.Text = kind switch
        {
            CatalogKind.Mod => "Моды",
            CatalogKind.ResourcePack => "Ресурспаки",
            CatalogKind.Shader => "Шейдеры",
            CatalogKind.Modpack => "Модпаки",
            _ => "Каталог"
        };
        PageSubtitleText.Text = kind switch
        {
            CatalogKind.Mod => "Моды для вашей сборки в один клик — из выбранного источника.",
            CatalogKind.ResourcePack => "Новые краски для вашего мира: текстуры, интерфейс и атмосфера.",
            CatalogKind.Shader => "Свет, вода и тени: шейдеры в папку shaderpacks выбранной сборки.",
            CatalogKind.Modpack => "Готовые сборки: модпак развернётся в новую сборку со своими модами и настройками.",
            _ => ""
        };

        _initializingFilters = true;
        SourceModrinthRadio.IsChecked = true;
        SortCombo.ItemsSource = new[]
        {
            new FilterOption("По популярности", "downloads"),
            new FilterOption("По релевантности", "relevance"),
            new FilterOption("Новые", "newest"),
            new FilterOption("Обновлённые", "updated"),
            new FilterOption("По подпискам", "follows")
        };
        SortCombo.SelectedIndex = 0;
        CategoryCombo.ItemsSource = kind switch
        {
            CatalogKind.Mod => ModCategories,
            CatalogKind.ResourcePack => PackCategories,
            CatalogKind.Shader => ShaderCategories,
            CatalogKind.Modpack => ModpackCategories,
            _ => ModCategories
        };
        CategoryCombo.SelectedIndex = 0;
        if (kind == CatalogKind.Modpack)
        {
            // Модпак создаёт новую сборку, версия игры берётся из индекса модпака.
            TargetCombo.Visibility = Visibility.Collapsed;
            TargetCombo.SelectedItem = null;
        }
        TargetCombo.ItemsSource = _services.Instances.Instances;
        TargetCombo.SelectedItem = _services.Instances.Selected ?? _services.Instances.Instances.FirstOrDefault();
        ApplySourceUi();
        _initializingFilters = false;

        _services.Instances.SelectionChanged += (_, _) =>
        {
            if (kind == CatalogKind.Modpack) return;
            if (TargetCombo.SelectedItem is null && _services.Instances.Selected is not null)
            {
                _initializingFilters = true;
                TargetCombo.SelectedItem = _services.Instances.Selected;
                _initializingFilters = false;
            }
        };

        Loaded += OnLoaded;
    }

    private static readonly FilterOption[] ModCategories =
    {
        new("Все категории", ""),
        new("Оптимизация", "optimization"),
        new("Технологии", "technology"),
        new("Магия", "magic"),
        new("Приключения", "adventure"),
        new("Декор", "decoration"),
        new("Утилиты", "utility"),
        new("Хранилища", "storage"),
        new("Библиотеки", "library")
    };

    private static readonly FilterOption[] ShaderCategories =
    {
        new("Все категории", ""),
        new("Реализм", "realistic"),
        new("Фэнтези", "fantasy"),
        new("Мультяшные", "cartoon"),
        new("Атмосфера", "atmospheric"),
        new("Кинематографичные", "cinematic"),
        new("Средневековье", "medieval"),
        new("Минимализм", "simplistic")
    };

    private static readonly FilterOption[] ModpackCategories =
    {
        new("Все категории", ""),
        new("Технологии", "technology"),
        new("Магия", "magic"),
        new("Приключения", "adventure"),
        new("Оптимизация", "optimization"),
        new("Хардкор", "hardcore"),
        new("Квесты", "quests"),
        new("Мультиплеер", "multiplayer"),
        new("Фэнтези", "fantasy")
    };

    private static readonly FilterOption[] PackCategories =
    {
        new("Все категории", ""),
        new("Реализм", "realistic"),
        new("Мультяшные", "cartoon"),
        new("Минимализм", "simplistic"),
        new("Средневековье", "medieval"),
        new("Фэнтези", "fantasy"),
        new("Современные", "modern"),
        new("Тематические", "themed"),
        new("128×", "128x"),
        new("256×", "256x")
    };

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_loaded) return;
        _loaded = true;
        await SearchAsync(false);
    }

    private async Task SearchAsync(bool append)
    {
        if (!_loaded) return;
        if (append && _results.Count == 0) append = false;

        _searchCts?.Cancel();
        _searchCts?.Dispose();
        var cts = new CancellationTokenSource();
        _searchCts = cts;
        var ct = cts.Token;
        _searching = true;

        var target = _kind == CatalogKind.Modpack
            ? null
            : TargetCombo.SelectedItem as GameInstance ?? _services.Instances.Selected;
        if (!append)
        {
            LoadingPanel.Visibility = Visibility.Visible;
            ErrorPanel.Visibility = Visibility.Collapsed;
            EmptyPanel.Visibility = Visibility.Collapsed;
            ResultsScroll.Visibility = Visibility.Collapsed;
        }
        LoadMoreButton.IsEnabled = false;

        var query = new ModrinthSearchQuery
        {
            Query = SearchBox.Text.Trim(),
            Kind = _kind,
            GameVersion = _kind == CatalogKind.Modpack ? null : target?.MinecraftVersion,
            Loader = _kind == CatalogKind.Mod ? target?.Loader : null,
            Category = (CategoryCombo.SelectedItem as FilterOption)?.Value,
            Sort = (SortCombo.SelectedItem as FilterOption)?.Value ?? "downloads",
            Offset = append ? _results.Count : 0,
            Limit = 18
        };
        LoadingText.Text = $"Ищем в {_source.Title()}…";

        try
        {
            var result = _source switch
            {
                CatalogSource.CurseForge => await _services.CurseForge.SearchAsync(query, ct),
                CatalogSource.MinecraftInside => await _services.MinecraftInside.SearchAsync(query, ct),
                _ => await _services.Modrinth.SearchAsync(query, ct)
            };
            if (ct.IsCancellationRequested) return;
            if (!append) _results.Clear();
            _results.AddRange(result.Hits);
            _total = result.TotalHits;
            ProjectsList.ItemsSource = null;
            ProjectsList.ItemsSource = _results.ToList();

            var context = target is null ? "" : $"· Minecraft {target.MinecraftVersion}";
            if (_kind == CatalogKind.Mod && target is not null)
                context += $" · {target.Loader.Display()}";
            if (_kind == CatalogKind.Modpack)
                context = "· любая версия игры";
            if (_source == CatalogSource.MinecraftInside)
                context += " · сайт Minecraft Inside";
            if (_source == CatalogSource.CurseForge)
                context += " · CurseForge";
            ResultsContextText.Text = context;
            ResultsCountText.Text = _total > 0 ? $"Найдено {Fmt.Compact(_total)}" : "Ничего не найдено";
            LoadMoreButton.Visibility = _source != CatalogSource.MinecraftInside && _results.Count < _total
                ? Visibility.Visible
                : Visibility.Collapsed;
            EmptyPanel.Visibility = _results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            ResultsScroll.Visibility = _results.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            ErrorPanel.Visibility = Visibility.Collapsed;
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            if (append)
            {
                _services.Ui.ShowToast("Не удалось загрузить ещё", ex.Message, ToastKind.Warning);
            }
            else
            {
                ErrorText.Text = string.IsNullOrWhiteSpace(ex.Message)
                    ? $"Не удалось связаться с {_source.Title()}"
                    : ex.Message;
                ErrorPanel.Visibility = Visibility.Visible;
                ResultsScroll.Visibility = Visibility.Collapsed;
                EmptyPanel.Visibility = Visibility.Collapsed;
                ResultsCountText.Text = "Ошибка загрузки";
                ResultsContextText.Text = "";
            }
        }
        finally
        {
            if (ReferenceEquals(_searchCts, cts))
            {
                _searching = false;
                LoadingPanel.Visibility = Visibility.Collapsed;
                LoadMoreButton.IsEnabled = true;
            }
        }
    }

    private async void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_initializingFilters || !_loaded || _searching) return;
        await SearchAsync(false);
    }

    private async void Target_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_initializingFilters || !_loaded || _searching) return;
        if (TargetCombo.SelectedItem is GameInstance instance)
            _services.Instances.Selected = instance;
        await SearchAsync(false);
    }

    private async void Search_Click(object sender, RoutedEventArgs e) => await SearchAsync(false);

    private async void Retry_Click(object sender, RoutedEventArgs e) => await SearchAsync(false);

    private async void LoadMore_Click(object sender, RoutedEventArgs e) => await SearchAsync(true);

    private async void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        await SearchAsync(false);
    }

    private async void ResetFilters_Click(object sender, RoutedEventArgs e)
    {
        _initializingFilters = true;
        SearchBox.Text = string.Empty;
        SortCombo.SelectedIndex = 0;
        CategoryCombo.SelectedIndex = 0;
        _initializingFilters = false;
        await SearchAsync(false);
    }

    private async void Source_Checked(object sender, RoutedEventArgs e)
    {
        if (_initializingFilters) return;
        if (sender is not RadioButton { Tag: string tag } || !Enum.TryParse<CatalogSource>(tag, out var source)) return;
        if (_source == source) return;
        _source = source;
        ApplySourceUi();
        if (_loaded) await SearchAsync(false);
    }

    private async void OpenSource_Click(object sender, RoutedEventArgs e) => UIService.OpenUrl(_source.SiteUrl());

    private void ApplySourceUi()
    {
        SourceBadgeText.Text = _source switch
        {
            CatalogSource.CurseForge => string.IsNullOrWhiteSpace(_services.Settings.Current.CurseForgeApiKey)
                ? "CurseForge · нужен API-ключ"
                : "CurseForge API",
            CatalogSource.MinecraftInside => "minecraft-inside.ru · браузер",
            _ => "Modrinth API"
        };
        SourceSiteText.Text = _source switch
        {
            CatalogSource.CurseForge => "curseforge.com",
            CatalogSource.MinecraftInside => "minecraft-inside.ru",
            _ => "modrinth.com"
        };
        SearchBox.Tag = _source == CatalogSource.MinecraftInside
            ? "Поиск по Minecraft Inside…"
            : $"Поиск на {_source.Title()}…";
    }

    private void Project_Click(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && FindAncestor<Button>(source) is not null) return;
        if (sender is FrameworkElement { Tag: ModrinthProject project })
            UIService.OpenUrl(project.ProjectUrl);
    }

    private void Install_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ModrinthProject project }) return;
        if (!project.CanInstall)
        {
            UIService.OpenUrl(project.ProjectUrl);
            return;
        }
        var dialog = new InstallDialog(_services, project, _kind);
        dialog.Completed += async (_, installed) =>
        {
            if (!installed) return;
            if (dialog.Result is { } target)
            {
                await _services.Instances.RefreshStatsAsync(target);
                target.IsInstalled = _services.Meta.IsBaseVersionDownloaded(target.MinecraftVersion);
            }
        };
        _services.Ui.ShowDialog(dialog, 590);
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T typed) return typed;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private sealed record FilterOption(string Label, string Value);
}
