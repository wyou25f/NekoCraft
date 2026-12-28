using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using NekoCraft.Launcher.Dialogs;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Views;

public sealed class NewsCard
{
    public string Title { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public string TagText { get; init; } = string.Empty;
    public string DateText { get; init; } = string.Empty;
    public string Source { get; init; } = string.Empty;
    public string Url { get; init; } = string.Empty;
    public string FallbackGlyph { get; init; } = "N";
    public Bitmap? Image { get; init; }
    public bool HasImage => Image is not null;
}

public partial class HomePage : UserControl, IPage
{
    private readonly AppServices _services;
    private readonly ObservableCollection<NewsCard> _news = new();
    private DateTime _newsLoadedUtc = DateTime.MinValue;
    private bool _loadingNews;
    private bool _subscribed;

    public HomePage() : this(App.Services) { }

    public HomePage(AppServices services)
    {
        _services = services;
        InitializeComponent();
        NewsList.ItemsSource = _news;
        var statTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        statTimer.Tick += (_, _) => { if (VisualRoot is not null) RefreshStats(); };
        AttachedToVisualTree += (_, _) => statTimer.Start();
        DetachedFromVisualTree += (_, _) => statTimer.Stop();
        AttachedToVisualTree += (_, _) =>
        {
            if (_subscribed) return;
            _subscribed = true;
            _services.Instances.SelectionChanged += OnExternalChange;
            _services.Instances.CollectionChanged += OnExternalChange;
            _services.Accounts.Changed += OnExternalChange;
            _services.Settings.Changed += OnExternalChange;
            _services.Profile.Changed += OnExternalChange;
            RefreshAll();
        };
    }

    private void OnExternalChange(object? sender, EventArgs e)
    {
        if (Dispatcher.UIThread.CheckAccess()) { RefreshAll(); return; }
        Dispatcher.UIThread.Post(RefreshAll);
    }

    public async Task OnActivatedAsync()
    {
        RefreshAll();
        if (_news.Count == 0 || DateTime.UtcNow - _newsLoadedUtc > TimeSpan.FromMinutes(15))
            await LoadNewsAsync(false);
    }

    private void RefreshAll()
    {
        RefreshHero();
        RefreshStats();
    }

    private void RefreshHero()
    {
        var inst = _services.Instances.Selected;
        if (inst is null)
        {
            HeroName.Text = "Нет сборки";
            HeroDescription.Text = "Создайте первую сборку — лаунчер сам скачает нужные версии и библиотеки.";
            HeroVersionChip.Text = "—";
            HeroLoaderChip.Text = "—";
            HeroModsChip.Text = "—";
            HeroInitial.Text = "?";
            HeroPlayButton.IsEnabled = false;
            StatVersion.Text = "—";
            StatLoader.Text = "—";
            StatMods.Text = "Модов: 0";
            StatPacks.Text = "Паков: 0";
            HeroStatusText.Text = "Нет сборки";
            return;
        }
        HeroName.Text = inst.Name;
        HeroDescription.Text = string.IsNullOrWhiteSpace(inst.Note) ? inst.FullVersionText : inst.Note!;
        HeroVersionChip.Text = "Minecraft " + inst.MinecraftVersion;
        HeroLoaderChip.Text = inst.LoaderText;
        HeroModsChip.Text = inst.ModsCount == 0 ? "Без модов" : $"{inst.ModsCount} модов";
        HeroInitial.Text = inst.Initials;
        HeroPlayButton.IsEnabled = true;
        StatVersion.Text = inst.MinecraftVersion;
        StatLoader.Text = inst.LoaderText;
        StatMods.Text = $"Модов: {inst.ModsCount}";
        StatPacks.Text = $"Паков: {inst.ResourcePacksCount}";
        HeroStatusText.Text = "Готова";
    }

    private void RefreshStats()
    {
        var inst = _services.Instances.Selected;
        var settings = _services.Settings.Current;
        var mb = _services.Settings.EffectiveMemory(inst);
        StatMemory.Text = mb >= 1024 ? $"{mb / 1024d:0.#} ГБ выделено" : $"{mb} МБ выделено";

        var runtimes = _services.Java.Runtimes;
        StatJava.Text = runtimes.Count == 0
            ? "Скачается автоматически при запуске"
            : $"{runtimes.Count} шт. · до Java {runtimes.Max(r => r.MajorVersion)}";

        var account = _services.Accounts.Active;
        StatAccount.Text = account is null
            ? $"Офлайн · {settings.Nickname}"
            : $"{account.KindText} · {account.Name}";
        HeroAccountInitial.Text = account?.Initial ?? (string.IsNullOrWhiteSpace(settings.Nickname) ? "?" : settings.Nickname[..1].ToUpperInvariant());
        HeroAccountName.Text = account is null ? (string.IsNullOrWhiteSpace(settings.Nickname) ? "Офлайн-профиль" : settings.Nickname) : account.Name;
        HeroAccountKind.Text = account is null ? "локальный профиль" : $"{account.KindText} · онлайн";
    }

    private async Task LoadNewsAsync(bool force)
    {
        if (_loadingNews) return;
        _loadingNews = true;
        NewsStatus.IsVisible = true;
        NewsStatus.Text = "Загружаем новости…";
        try
        {
            var items = await _services.News.GetNewsAsync(force);
            _newsLoadedUtc = DateTime.UtcNow;
            var cards = new List<NewsCard>();
            foreach (var item in items.Take(6))
            {
                Bitmap? image = null;
                if (item.HasImage && !string.IsNullOrWhiteSpace(item.ImageUrl))
                {
                    try { image = await _services.Images.GetAsync(item.ImageUrl!, 360); }
                    catch { image = null; }
                }
                cards.Add(new NewsCard
                {
                    Title = item.Title,
                    Summary = item.Summary,
                    TagText = item.TagText,
                    DateText = item.DateText,
                    Source = item.Source,
                    Url = item.ReadMoreUrl ?? string.Empty,
                    FallbackGlyph = string.IsNullOrWhiteSpace(item.Category) ? "N" : item.Category.Trim()[..1].ToUpperInvariant(),
                    Image = image
                });
            }
            _news.Clear();
            foreach (var card in cards) _news.Add(card);
            NewsStatus.IsVisible = _news.Count == 0;
            NewsStatus.Text = _news.Count == 0 ? "Пока нет свежих новостей. Загляните позже." : string.Empty;
        }
        catch (Exception ex)
        {
            NewsStatus.IsVisible = true;
            NewsStatus.Text = "Не удалось загрузить новости: " + ex.Message;
        }
        finally
        {
            _loadingNews = false;
        }
    }

    private async void NewsRefresh_Click(object? sender, RoutedEventArgs e) => await LoadNewsAsync(true);

    private void NewsCard_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { Tag: string url } && !string.IsNullOrWhiteSpace(url))
            UIService.OpenUrl(url);
    }

    private void HeroPlay_Click(object? sender, RoutedEventArgs e)
        => _ = _services.Launcher.PlaySelectedAsync();

    private async void HeroConfigure_Click(object? sender, RoutedEventArgs e)
    {
        var inst = _services.Instances.Selected;
        if (inst is null) { _services.Ui.Navigate("instances"); return; }
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        try
        {
            await InstanceSettingsDialog.ShowAsync(owner, _services, inst);
        }
        catch { /* диалог сам показывает ошибки */ }
        RefreshAll();
    }
    private void OpenFolder_Click(object? sender, RoutedEventArgs e)
    {
        var inst = _services.Instances.Selected;
        if (inst is null) { _services.Ui.Navigate("instances"); return; }
        _services.Instances.EnsureFolders(inst);
        UIService.OpenFolder(inst.GameRoot);
    }
    private void GoInstances_Click(object? sender, RoutedEventArgs e) => _services.Ui.Navigate("instances");
    private void GoCatalog_Click(object? sender, RoutedEventArgs e) => _services.Ui.Navigate("catalog");
    private void GoSkins_Click(object? sender, RoutedEventArgs e) => _services.Ui.Navigate("skins");
    private void GoAccounts_Click(object? sender, RoutedEventArgs e) => _services.Ui.Navigate("accounts");
}
