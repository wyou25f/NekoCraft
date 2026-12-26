using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NekoCraft.Launcher.Controls;
using NekoCraft.Launcher.Dialogs;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Pages;

public partial class HomePage : UserControl
{
    private readonly AppServices _services;
    private bool _loaded;
    private bool _newsBusy;
    private bool _statsBusy;

    public HomePage(AppServices services)
    {
        _services = services;
        InitializeComponent();
        Loaded += OnLoaded;
        _services.Instances.SelectionChanged += (_, _) => UpdateHero();
        _services.Instances.CollectionChanged += (_, _) =>
        {
            UpdateLists();
            _ = RefreshStatsAsync();
        };
        _services.Servers.Servers.CollectionChanged += (_, _) => UpdateLists();
        _services.Settings.Changed += (_, _) =>
        {
            UpdateIdentity();
            UpdateHero();
            UpdateMascot();
        };
        UpdateIdentity();
        UpdateHero();
        UpdateLists();
        UpdateMascot();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateIdentity();
        UpdateHero();
        UpdateMascot();
        UpdateLists();
        if (!_loaded)
        {
            _loaded = true;
            PageRoot.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
            await LoadNewsAsync(false);
            _ = PingServersAsync();
        }
        _ = RefreshStatsAsync();
    }

    private void UpdateIdentity()
    {
        var nickname = _services.Settings.SafeNickname();
        var hour = DateTime.Now.Hour;
        var greeting = hour switch
        {
            >= 5 and < 12 => "Доброе утро",
            >= 12 and < 18 => "Добрый день",
            >= 18 and < 23 => "Добрый вечер",
            _ => "Доброй ночи"
        };
        GreetingText.Text = $"{greeting}, {nickname}!";
        TodayText.Text = Fmt.Capitalize(Fmt.Today(DateTime.Now));
    }

    private void UpdateHero()
    {
        var instance = _services.Instances.Selected;
        if (instance is null)
        {
            HeroName.Text = "Создайте сборку";
            HeroVersionText.Text = "—";
            HeroLoaderText.Text = "Minecraft";
            HeroMemoryText.Text = "—";
            HeroNote.Text = "Выберите готовую сборку или создайте новую — моды, ресурспаки и Java уже ждут внутри.";
            HeroLaunch.SetIdle("Играть", "Нет выбранной сборки");
            HeroLaunch.IsEnabled = false;
            return;
        }

        HeroLaunch.IsEnabled = true;
        HeroName.Text = instance.Name;
        HeroVersionText.Text = instance.MinecraftVersion;
        HeroLoaderText.Text = instance.LoaderText;
        var loaderKeyPrefix = instance.Loader switch
        {
            LoaderKind.Forge => "LoaderForge",
            LoaderKind.NeoForge => "LoaderNeoForge",
            LoaderKind.Fabric => "LoaderFabric",
            LoaderKind.OptiFine => "LoaderOptiFine",
            LoaderKind.ForgeOptiFine => "LoaderCombo",
            _ => "LoaderVanilla"
        };
        HeroLoaderTag.Background = (Brush)FindResource(loaderKeyPrefix + "SoftBrush");
        HeroLoaderTag.BorderBrush = (Brush)FindResource(loaderKeyPrefix + "Brush");
        HeroLoaderText.Foreground = (Brush)FindResource(loaderKeyPrefix + "Brush");
        HeroMemoryText.Text = $"{_services.Settings.EffectiveMemory(instance) / 1024d:0.#} ГБ";
        HeroNote.Text = string.IsNullOrWhiteSpace(instance.Note)
            ? $"{instance.FullVersionText}. Всё готово к приключениям."
            : instance.Note;
        HeroLaunch.SetIdle("Играть", instance.FullVersionText);
    }

    private void UpdateMascot()
        => HeroMascot.Visibility = _services.Settings.Current.ShowMascot
            ? Visibility.Visible
            : Visibility.Collapsed;

    private void UpdateLists()
    {
        HomeInstancesList.ItemsSource = _services.Instances.Instances.Take(3).ToList();
        HomeServersList.ItemsSource = _services.Servers.Servers.Take(3).ToList();
        StatInstancesText.Text = _services.Instances.Instances.Count.ToString();
    }

    private async Task RefreshStatsAsync()
    {
        if (_statsBusy) return;
        _statsBusy = true;
        try
        {
            long disk = 0;
            var mods = 0;
            var packs = 0;
            var worlds = 0;
            foreach (var instance in _services.Instances.Instances.ToList())
            {
                await _services.Instances.RefreshStatsAsync(instance);
                instance.IsInstalled = _services.Meta.IsBaseVersionDownloaded(instance.MinecraftVersion);
                mods += instance.ModsCount;
                packs += instance.ResourcePacksCount;
                worlds += instance.WorldsCount;
                disk += instance.DiskBytes;
            }

            if (!IsLoaded) return;
            StatModsText.Text = mods.ToString();
            StatWorldsText.Text = worlds.ToString();
            StatDiskText.Text = Fmt.Bytes(disk);
            StatInstancesText.Text = _services.Instances.Instances.Count.ToString();
        }
        catch { /* статистика не критична */ }
        finally { _statsBusy = false; }
    }

    private async Task LoadNewsAsync(bool force)
    {
        if (_newsBusy) return;
        _newsBusy = true;
        RefreshNewsButton.IsEnabled = false;
        NewsLoadingPanel.Visibility = Visibility.Visible;
        try
        {
            var news = await _services.News.GetNewsAsync(force);
            NewsList.ItemsSource = news;
            var fallback = news.Any(n => n.IsFallback);
            NewsStatusText.Text = fallback
                ? "Свежие новости временно недоступны — показываем заметки NekoCraft"
                : "Официальные новости с Minecraft.net";
        }
        catch (Exception ex)
        {
            NewsStatusText.Text = "Не удалось загрузить новости: " + ex.Message;
            NewsList.ItemsSource = null;
        }
        finally
        {
            _newsBusy = false;
            RefreshNewsButton.IsEnabled = true;
            NewsLoadingPanel.Visibility = Visibility.Collapsed;
        }
    }

    private async Task PingServersAsync()
    {
        var tasks = _services.Servers.Servers.Take(3).Select(async server =>
        {
            server.Status.State = ServerState.Pinging;
            try
            {
                var status = await _services.Ping.PingAsync(server.Address);
                await Dispatcher.InvokeAsync(() => server.Status = status);
            }
            catch
            {
                await Dispatcher.InvokeAsync(() =>
                {
                    server.Status.State = ServerState.Offline;
                    server.Status.Motd = "Не удалось проверить сервер";
                });
            }
        }).ToList();
        await Task.WhenAll(tasks);
    }

    private async void RefreshNews_Click(object sender, RoutedEventArgs e) => await LoadNewsAsync(true);

    private void CreateInstance_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new CreateInstanceDialog(_services);
        dialog.Completed += (_, created) =>
        {
            if (!created) return;
            UpdateLists();
            UpdateHero();
            _ = RefreshStatsAsync();
        };
        _services.Ui.ShowDialog(dialog, 650);
    }

    private void EditHeroInstance_Click(object sender, RoutedEventArgs e)
    {
        var instance = _services.Instances.Selected;
        if (instance is null)
        {
            _services.Ui.ShowToast("Нет выбранной сборки", "Сначала создайте или выберите сборку.", ToastKind.Warning);
            return;
        }

        var dialog = new InstanceSettingsDialog(_services, instance);
        dialog.Completed += (_, saved) =>
        {
            if (!saved) return;
            UpdateLists();
            UpdateHero();
        };
        _services.Ui.ShowDialog(dialog, 690);
    }

    private void HeroLaunch_PlayRequested(object? sender, EventArgs e)
    {
        var instance = _services.Instances.Selected;
        if (instance is null)
        {
            _services.Ui.ShowToast("Нет сборки", "Создайте сборку, чтобы запустить Minecraft.", ToastKind.Warning);
            return;
        }
        _ = _services.Launcher.PlayAsync(instance);
    }

    private void News_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: NewsItem news })
            UIService.OpenUrl(news.ReadMoreUrl);
    }

    private void InstanceRow_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: GameInstance instance })
            _services.Instances.Selected = instance;
        _services.Ui.Navigate("instances");
    }

    private void ServerRow_Click(object sender, RoutedEventArgs e) => _services.Ui.Navigate("servers");
    private void AllInstances_Click(object sender, RoutedEventArgs e) => _services.Ui.Navigate("instances");
    private void AllServers_Click(object sender, RoutedEventArgs e) => _services.Ui.Navigate("servers");
    private void OpenMinecraftSite_Click(object sender, RoutedEventArgs e) => UIService.OpenUrl("https://www.minecraft.net/");
}
