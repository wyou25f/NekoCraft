using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using NekoCraft.Launcher.Controls;
using NekoCraft.Launcher.Dialogs;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Pages;
using NekoCraft.Launcher.Services;
using NekoCraft.Launcher.Theme;

namespace NekoCraft.Launcher;

public partial class MainWindow : Window
{
    private readonly AppServices _services;
    private readonly Dictionary<string, UserControl> _pages = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, RadioButton> _navButtons;
    private readonly Dictionary<string, string> _titles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["home"] = "Главная",
        ["instances"] = "Сборки",
        ["profile"] = "Профиль и скины",
        ["accounts"] = "Аккаунты",
        ["skins"] = "Каталог скинов",
        ["console"] = "Консоль",
        ["mods"] = "Моды",
        ["packs"] = "Ресурспаки",
        ["shaders"] = "Шейдеры",
        ["modpacks"] = "Модпаки",
        ["servers"] = "Серверы",
        ["about"] = "Об игре",
        ["settings"] = "Настройки"
    };

    private UserControl? _dialog;
    private string _currentKey = "home";
    private bool _suppressNav;
    private bool _forceClose;
    private bool _exitAnimating;
    private bool _entrancePlayed;

    public MainWindow(AppServices services)
    {
        _services = services;
        InitializeComponent();
        DataContext = _services;

        _navButtons = new Dictionary<string, RadioButton>(StringComparer.OrdinalIgnoreCase)
        {
            ["home"] = NavHome,
            ["instances"] = NavInstances,
            ["profile"] = NavProfile,
            ["accounts"] = NavAccounts,
            ["skins"] = NavSkins,
            ["console"] = NavConsole,
            ["mods"] = NavMods,
            ["packs"] = NavPacks,
            ["shaders"] = NavShaders,
            ["modpacks"] = NavModpacks,
            ["servers"] = NavServers,
            ["about"] = NavAbout,
            ["settings"] = NavSettings
        };

        Opacity = 0;

        ApplyWindowPlacement();
        _services.Downloads.ActiveJobChanged += OnDownloadChanged;
        _services.Downloads.Updated += OnDownloadChanged;
        _services.Instances.SelectionChanged += (_, _) => UpdateSelectionUi();
        _services.Instances.CollectionChanged += (_, _) => UpdateSelectionUi();
        _services.Accounts.Changed += (_, _) => Dispatcher.BeginInvoke(UpdateIdentity);
        _services.Settings.Changed += (_, _) =>
        {
            ThemeManager.ApplyAccent(_services.Settings.Current.AccentName);
            ThemeManager.ApplyMotion(_services.Settings.Current.MotionLevel);
            Scene.RefreshMotion();
            UpdateIdentity();
            _ = RefreshJavaStatusAsync();
        };
        _services.Launch.GameExited += (_, _) => Dispatcher.BeginInvoke(UpdateSelectionUi);
        _services.Launch.GameStarted += (_, _) => Dispatcher.BeginInvoke(UpdateSelectionUi);

        Loaded += OnLoaded;
        Closing += OnClosing;
        FooterRuntimeText.Text = $"{Environment.OSVersion.VersionString} · .NET {Environment.Version.Major}";
    }

    public string CurrentPageKey => _currentKey;

    public AppServices Services => _services;

    public ScrollViewer? PageScrollViewer => FindScrollViewer(PageHost);

    private static ScrollViewer? FindScrollViewer(DependencyObject root)
    {
        if (root is ScrollViewer viewer) return viewer;
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            if (VisualTreeHelper.GetChild(root, i) is { } child && FindScrollViewer(child) is { } found)
                return found;
        }
        return null;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        NavigateTo("home");
        UpdateIdentity();
        UpdateSelectionUi();
        UpdateDownloadFooter();
        _ = RefreshJavaStatusAsync();
        _ = CheckUpdatesOnStartupAsync();
        PlayEntrance();
        foreach (var instance in _services.Instances.Instances)
        {
            var local = instance;
            _ = Task.Run(async () =>
            {
                try
                {
                    await _services.Instances.RefreshStatsAsync(local);
                    local.IsInstalled = _services.Meta.IsBaseVersionDownloaded(local.MinecraftVersion);
                }
                catch { /* статистика не критична */ }
            });
        }
    }

    private async Task CheckUpdatesOnStartupAsync()
    {
        try
        {
            if (!_services.Settings.Current.CheckUpdatesOnStartup) return;
            var args = Environment.GetCommandLineArgs();
            if (args.Any(a => a is "--shots" or "--selftest")) return;
            var info = await _services.Updates.CheckAsync();
            if (info is null || string.IsNullOrWhiteSpace(info.AssetUrl)) return;
            _services.Ui.Post(() => _services.Ui.ShowToast(
                "Доступно обновление",
                $"NekoCraft {info.Version} уже на GitHub — установить можно в Настройках → «Обновления лаунчера».",
                ToastKind.Success));
        }
        catch { /* проверка обновлений при старте не критична */ }
    }

    /// <summary>Плавное появление лаунчера после сплэша.</summary>
    public void PlayEntrance()
    {
        if (_entrancePlayed) return;
        _entrancePlayed = true;
        var duration = ThemeManager.Duration(620);
        if (duration <= TimeSpan.Zero)
        {
            Opacity = 1;
            return;
        }

        WindowFrame.RenderTransformOrigin = new Point(0.5, 0.5);
        var scale = new ScaleTransform(0.988, 0.988);
        WindowFrame.RenderTransform = scale;
        var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.988, 1, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.988, 1, duration) { EasingFunction = ease });
    }

    private void ApplyWindowPlacement()
    {
        var settings = _services.Settings.Current;
        Width = Math.Max(MinWidth, settings.WindowWidth);
        Height = Math.Max(MinHeight, settings.WindowHeight);
        if (settings.WindowMaximized) WindowState = WindowState.Maximized;
    }

    public void NavigateTo(string key)
    {
        key = key.ToLowerInvariant();
        if (key is not ("home" or "instances" or "profile" or "accounts" or "skins" or "console" or "mods" or "packs" or "shaders" or "modpacks" or "servers" or "about" or "settings"))
            key = "home";

        if (!_pages.TryGetValue(key, out var page))
        {
            page = key switch
            {
                "home" => new HomePage(_services),
                "instances" => new InstancesPage(_services),
                "profile" => new ProfilePage(_services),
                "accounts" => new AccountsPage(_services),
                "skins" => new SkinsPage(_services),
                "console" => new ConsolePage(_services),
                "mods" => new CatalogPage(_services, CatalogKind.Mod),
                "packs" => new CatalogPage(_services, CatalogKind.ResourcePack),
                "shaders" => new CatalogPage(_services, CatalogKind.Shader),
                "modpacks" => new CatalogPage(_services, CatalogKind.Modpack),
                "servers" => new ServersPage(_services),
                "about" => new AboutPage(_services),
                "settings" => new SettingsPage(_services),
                _ => new HomePage(_services)
            };
            _pages[key] = page;
        }

        var changed = !ReferenceEquals(PageHost.Content, page);
        _currentKey = key;
        PageHost.Content = page;
        CrumbText.Text = _titles.GetValueOrDefault(key, "Главная");
        if (_navButtons.TryGetValue(key, out var button))
        {
            _suppressNav = true;
            button.IsChecked = true;
            _suppressNav = false;
        }

        if (changed) AnimatePage(page);
    }

    private void AnimatePage(UserControl page)
    {
        var duration = ThemeManager.Duration(330);
        if (duration <= TimeSpan.Zero)
        {
            page.Opacity = 1;
            return;
        }

        var scale = new ScaleTransform(0.992, 0.992);
        var slide = new TranslateTransform(0, 18);
        var group = new TransformGroup();
        group.Children.Add(scale);
        group.Children.Add(slide);
        page.RenderTransformOrigin = new Point(0.5, 0.38);
        page.RenderTransform = group;
        page.Opacity = 0;

        var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };
        page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.992, 1, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.992, 1, duration) { EasingFunction = ease });
        slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(18, 0, duration) { EasingFunction = ease });
    }

    public void ShowConsole(GameInstance? instance)
    {
        NavigateTo("console");
        if (instance is not null && _pages.TryGetValue("console", out var page) && page is ConsolePage console)
            console.FocusInstance(instance);
    }

    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (_suppressNav || _navButtons is null || sender is not RadioButton radio) return;
        var key = _navButtons.FirstOrDefault(pair => ReferenceEquals(pair.Value, radio)).Key;
        if (string.IsNullOrEmpty(key) || key == _currentKey) return;
        NavigateTo(key);
    }

    private void UpdateSelectionUi()
    {
        var instance = _services.Instances.Selected;
        if (instance is null)
        {
            QuickInstanceName.Text = "Нет сборок";
            QuickInstanceVersion.Text = "Создайте первую";
            QuickInitials.Text = "+";
            QuickIcon.Background = (Brush)FindResource("InstanceGradient0");
            QuickPlayButton.IsEnabled = false;
            QuickPlayText.Text = "Играть";
        }
        else
        {
            QuickInstanceName.Text = instance.Name;
            QuickInstanceVersion.Text = instance.FullVersionText;
            QuickInitials.Text = instance.Initials;
            QuickIcon.Background = (Brush)FindResource("InstanceGradient" + instance.IconStyleIndex);
            QuickPlayButton.IsEnabled = !_services.Launch.IsGameRunning;
            QuickPlayText.Text = _services.Launch.IsGameRunning ? "Игра идёт" : "Играть";
        }

        if (_services.Downloads.ActiveJob is { IsRunning: true }) return;
        if (_services.Launch.IsGameRunning)
        {
            FooterStatusTitle.Text = "Minecraft запущен";
            FooterStatusDetail.Text = instance is null
                ? "Игра работает · вывод в разделе «Консоль»"
                : $"{instance.Name} · вывод в разделе «Консоль»";
            return;
        }

        FooterStatusTitle.Text = "Готов к запуску";
        FooterStatusDetail.Text = instance is null
            ? "Создайте сборку в разделе «Сборки»"
            : $"{instance.Name} · {instance.LoaderText}";
    }

    private void UpdateIdentity()
    {
        var account = _services.Accounts.Active;
        var nickname = !string.IsNullOrWhiteSpace(account?.Name)
            ? account!.Name.Trim()
            : string.IsNullOrWhiteSpace(_services.Settings.Current.Nickname)
                ? "Steve"
                : _services.Settings.Current.Nickname.Trim();
        PlayerNameText.Text = nickname;
        PlayerInitial.Text = nickname[..1].ToUpperInvariant();
        SidebarNameText.Text = nickname;
        SidebarInitial.Text = nickname[..1].ToUpperInvariant();
        SidebarAccountText.Text = account?.IsMicrosoft == true ? "Microsoft-аккаунт" : "офлайн-профиль";
    }

    private void NavScroll_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is ScrollViewer viewer)
        {
            viewer.ScrollToVerticalOffset(viewer.VerticalOffset - e.Delta / 2.0);
            e.Handled = true;
        }
    }

    private async Task RefreshJavaStatusAsync()
    {
        try
        {
            var runtimes = await _services.Java.DetectAsync();
            await Dispatcher.InvokeAsync(() =>
            {
                if (runtimes.Count == 0)
                {
                    JavaStatusText.Text = "Java не найдена";
                    JavaDot.Fill = (Brush)FindResource("DangerBrush");
                    return;
                }

                var preferred = _services.Settings.Current.JavaPath;
                var current = !string.IsNullOrWhiteSpace(preferred)
                    ? runtimes.FirstOrDefault(r => string.Equals(r.Path, JavaService.NormalizeJavaPath(preferred), StringComparison.OrdinalIgnoreCase))
                    : null;
                current ??= runtimes.OrderByDescending(r => r.MajorVersion).First();
                JavaStatusText.Text = $"Java {current.MajorVersion}" + (string.IsNullOrWhiteSpace(current.Vendor) ? "" : " · " + current.Vendor);
                JavaDot.Fill = (Brush)FindResource("SuccessBrush");
            });
        }
        catch
        {
            await Dispatcher.InvokeAsync(() =>
            {
                JavaStatusText.Text = "Java не проверена";
                JavaDot.Fill = (Brush)FindResource("WarningBrush");
            });
        }
    }

    private void OnDownloadChanged(object? sender, EventArgs e)
        => Dispatcher.BeginInvoke(UpdateDownloadFooter);

    private void UpdateDownloadFooter()
    {
        var job = _services.Downloads.ActiveJob;
        var active = job is { IsRunning: true };
        ActiveFooterPanel.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        IdleFooterPanel.Visibility = active ? Visibility.Collapsed : Visibility.Visible;

        if (!active || job is null)
        {
            UpdateSelectionUi();
            return;
        }

        FooterStatusTitle.Text = "Идёт загрузка";
        FooterStatusDetail.Text = string.IsNullOrWhiteSpace(job.Subtitle) ? job.Title : $"{job.Title} · {job.Subtitle}";
        DownloadTitleText.Text = job.Title;
        DownloadPhaseText.Text = job.IsIndeterminate ? job.Phase : $"{job.SizeText} · {job.SpeedText}".Trim(' ', '·');
        DownloadPercentText.Text = job.IsIndeterminate ? "…" : job.PercentText;
        DownloadProgress.IsIndeterminate = job.IsIndeterminate;
        DownloadProgress.Value = job.ProgressValue;
        DownloadKindIcon.Data = (Geometry)FindResource(job.Icon switch
        {
            DownloadIcon.Rocket => "IconRocket",
            DownloadIcon.Mod => "IconMods",
            DownloadIcon.Pack => "IconPacks",
            DownloadIcon.Server => "IconServer",
            DownloadIcon.Java => "IconCode",
            _ => "IconDownload"
        });
    }

    public void ShowDialogContent(UserControl content, double width = 620)
    {
        CloseDialog(immediate: true);
        _dialog = content;
        DialogHost.Width = width;
        DialogHost.Content = content;
        if (content is DialogBase dialog)
        {
            void Handler(object? _, bool __)
            {
                dialog.Completed -= Handler;
                CloseDialog();
            }
            dialog.Completed += Handler;
        }

        ModalLayer.Visibility = Visibility.Visible;
        ModalLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170)));

        var duration = ThemeManager.Duration(180);
        if (duration > TimeSpan.Zero)
        {
            DialogHost.RenderTransformOrigin = new Point(0.5, 0.5);
            var scale = new ScaleTransform(0.965, 0.965);
            DialogHost.RenderTransform = scale;
            DialogHost.Opacity = 0;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            DialogHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.965, 1, duration) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.965, 1, duration) { EasingFunction = ease });
        }
        else
        {
            DialogHost.Opacity = 1;
        }

        content.Focus();
    }

    public void CloseDialog()
    {
        if (_dialog is DialogBase dialog && !dialog.IsFinished) dialog.Cancel();
        CloseDialog(false);
    }

    private void CloseDialog(bool immediate)
    {
        if (_dialog is null) return;
        if (_dialog is DialogBase db) db.Completed -= null;
        _dialog = null;
        DialogHost.Content = null;
        if (immediate)
        {
            ModalLayer.Visibility = Visibility.Collapsed;
            return;
        }

        var animation = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(130));
        animation.Completed += (_, _) =>
        {
            if (_dialog is null) ModalLayer.Visibility = Visibility.Collapsed;
        };
        ModalLayer.BeginAnimation(OpacityProperty, animation);
    }

    public async Task<bool> ShowConfirmAsync(string title, string message, string confirmText = "Удалить", bool danger = true)
    {
        var result = false;
        var dialog = new ConfirmDialog(title, message, confirmText, danger);
        dialog.Completed += (_, value) => result = value;
        ShowDialogContent(dialog, 470);
        await WaitForCloseAsync(dialog);
        return result;
    }

    private static async Task WaitForCloseAsync(DialogBase dialog)
    {
        if (dialog.IsFinished) return;
        var tcs = new TaskCompletionSource<bool>();
        void Handler(object? _, bool __) => tcs.TrySetResult(true);
        dialog.Completed += Handler;
        try { await tcs.Task; }
        finally { dialog.Completed -= Handler; }
    }

    public void ShowToast(string title, string message, ToastKind kind = ToastKind.Info)
    {
        if (!IsLoaded) return;
        while (ToastHost.Children.Count >= 4)
        {
            if (ToastHost.Children[0] is ToastView old) old.Close();
            else ToastHost.Children.RemoveAt(0);
        }

        var toast = new ToastView(title, message, kind);
        toast.Closed += (_, _) => ToastHost.Children.Remove(toast);
        ToastHost.Children.Add(toast);
    }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_forceClose) { SavePlacement(); return; }
        if (_services.Downloads.ActiveJob is { IsRunning: true })
        {
            e.Cancel = true;
            _ = ConfirmCloseWhileDownloadingAsync();
            return;
        }
        if (!SkipExitAnimation && ThemeManager.MotionScale > 0 && !_exitAnimating)
        {
            e.Cancel = true;
            _exitAnimating = true;
            PlayExit();
            return;
        }
        SavePlacement();
    }

    /// <summary>Режимы скриншотов и автотестов закрывают окно без задержки.</summary>
    public bool SkipExitAnimation { get; set; }

    private void PlayExit()
    {
        var duration = ThemeManager.Duration(240);
        if (duration <= TimeSpan.Zero)
        {
            _forceClose = true;
            Close();
            return;
        }

        WindowFrame.RenderTransformOrigin = new Point(0.5, 0.5);
        var scale = WindowFrame.RenderTransform as ScaleTransform ?? new ScaleTransform(1, 1);
        WindowFrame.RenderTransform = scale;
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var fade = new DoubleAnimation(Opacity, 0, duration) { EasingFunction = ease };
        var shrink = new DoubleAnimation(1, 1.018, duration) { EasingFunction = ease };
        fade.Completed += (_, _) =>
        {
            _forceClose = true;
            SavePlacement();
            Close();
        };
        BeginAnimation(OpacityProperty, fade);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, shrink);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, shrink);
    }

    private async Task ConfirmCloseWhileDownloadingAsync()
    {
        var ok = await ShowConfirmAsync(
            "Закрыть NekoCraft?",
            "Сейчас идёт загрузка. Если закрыть лаунчер, загрузка прервётся, а файлы Minecraft могут остаться недокачанными.",
            "Закрыть",
            true);
        if (!ok) return;
        _services.Downloads.CancelActive();
        _forceClose = true;
        Close();
    }

    private void SavePlacement()
    {
        try
        {
            var settings = _services.Settings.Current;
            if (!settings.SaveWindowPlacement) return;
            settings.WindowMaximized = WindowState == WindowState.Maximized;
            if (WindowState == WindowState.Normal)
            {
                settings.WindowWidth = ActualWidth;
                settings.WindowHeight = ActualHeight;
            }
            _ = _services.Settings.SaveAsync();
        }
        catch { /* ignored */ }
    }

    private void Titlebar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject source && FindAncestor<Button>(source) is not null) return;
        if (e.ClickCount == 2)
        {
            ToggleMaximized();
            return;
        }
        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { /* окно уже двигается */ }
        }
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

    private void ToggleMaximized()
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize_Click(object sender, RoutedEventArgs e) => ToggleMaximized();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_StateChanged(object sender, EventArgs e)
    {
        if (MaximizeGlyph is null) return;
        MaximizeGlyph.Text = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
        WindowFrame.BorderThickness = WindowState == WindowState.Maximized ? new Thickness(0) : new Thickness(1);
    }

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _dialog is not null)
        {
            if (_dialog is DialogBase dialog) dialog.Cancel();
            CloseDialog();
            e.Handled = true;
        }
    }

    private void Scrim_Click(object sender, MouseButtonEventArgs e)
    {
        if (_dialog is DialogBase { CloseOnScrimClick: true } dialog) dialog.Cancel();
        else if (_dialog is not DialogBase) CloseDialog();
    }

    private void QuickInstance_Click(object sender, MouseButtonEventArgs e)
    {
        if (FindAncestor<Button>(e.OriginalSource as DependencyObject) is not null) return;
        NavigateTo("instances");
    }

    private void QuickPlay_Click(object sender, RoutedEventArgs e)
    {
        _ = _services.Launcher.PlaySelectedAsync();
    }

    private void Settings_Click(object sender, RoutedEventArgs e) => NavigateTo("settings");

    private void AccountChip_Click(object sender, RoutedEventArgs e) => NavigateTo("profile");

    private void CancelDownload_Click(object sender, RoutedEventArgs e)
    {
        _services.Downloads.CancelActive();
        ShowToast("Загрузка отменена", "Отменяем текущую задачу…", ToastKind.Info);
    }
}
