using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using NekoCraft.Launcher.Dialogs;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;
using NekoCraft.Launcher.ViewModels;

namespace NekoCraft.Launcher.Views;

public partial class MainWindow : Window
{
    private readonly AppServices _services;
    private readonly Dictionary<string, Control> _pages = new();
    private Button[] _navButtons = Array.Empty<Button>();
    private bool _instanceChanging;

    public MainWindowViewModel ViewModel { get; }
    public AppServices Services => _services;
    public string CurrentKey { get; private set; } = "home";
    public Control? CurrentPageControl => PageHost.Content as Control;

    public MainWindow() : this(App.Services)
    {
    }

    public MainWindow(AppServices services)
    {
        _services = services;
        InitializeComponent();
        ViewModel = new MainWindowViewModel(services);
        DataContext = ViewModel;

        _pages["home"] = new HomePage(services);
        _pages["catalog"] = new CatalogPage(services);
        _pages["skins"] = new SkinsPage(services);
        _pages["instances"] = new InstancesPage(services);
        _pages["accounts"] = new AccountsPage(services);
        _pages["servers"] = new ServersPage(services);
        _pages["console"] = new ConsolePage(services);
        _pages["settings"] = new SettingsPage(services);

        WireUi();
        Opened += OnOpened;
        Closing += OnClosing;
        Closed += (_, _) => UnwireUi();
        NavTo("home");
    }

    private void WireUi()
    {
        _services.Ui.NavigateRequested += OnNavigateRequested;
        _services.Ui.OpenElyRequested += OnOpenElyRequested;
        _services.Ui.ShowConsoleRequested += OnShowConsoleRequested;
        _services.Ui.ToastRequested += OnToastRequested;
        _services.Ui.MinimizeRequested += OnMinimizeRequested;
        _services.Ui.ConfirmHandler = ConfirmAsync;
        _services.Instances.SelectionChanged += OnInstancesChanged;
        _services.Instances.CollectionChanged += OnInstancesChanged;
    }

    private void OnInstancesChanged(object? sender, EventArgs e) => Dispatcher.UIThread.Post(SyncInstanceCombo);

    private void UnwireUi()
    {
        _services.Ui.NavigateRequested -= OnNavigateRequested;
        _services.Ui.OpenElyRequested -= OnOpenElyRequested;
        _services.Ui.ShowConsoleRequested -= OnShowConsoleRequested;
        _services.Ui.ToastRequested -= OnToastRequested;
        _services.Ui.MinimizeRequested -= OnMinimizeRequested;
        if (_services.Ui.ConfirmHandler == ConfirmAsync) _services.Ui.ConfirmHandler = null;
        _services.Instances.SelectionChanged -= OnInstancesChanged;
        _services.Instances.CollectionChanged -= OnInstancesChanged;
    }

    private void OnNavigateRequested(string key) => Dispatcher.UIThread.Post(() => NavTo(key));
    private void OnToastRequested(string title, string message, ToastKind kind) => ViewModel.ShowToast(title, message, kind);
    private void OnMinimizeRequested() => Dispatcher.UIThread.Post(() => WindowState = WindowState.Minimized);

    private void OnOpenElyRequested(string? url)
    {
        Dispatcher.UIThread.Post(() =>
        {
            UIService.OpenUrl(string.IsNullOrWhiteSpace(url) ? "https://ely.by/" : url);
            ViewModel.ShowToast("Ely.by", "Страница открыта в браузере. Скины и плащи меняются на сайте Ely.by, а вход в лаунчер — кнопкой «Войти» на вкладке «Аккаунты».",
                ToastKind.Info);
        });
    }

    private void OnShowConsoleRequested(GameInstance? instance)
    {
        Dispatcher.UIThread.Post(() =>
        {
            NavTo("console");
            if (_pages["console"] is ConsolePage console) console.FocusInstance(instance);
        });
    }

    private Task<bool> ConfirmAsync(string title, string message, string confirmText, bool danger)
        => ConfirmDialog.ShowAsync(this, title, message, confirmText, danger);

    private void Nav_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string key }) NavTo(key);
    }

    public void NavTo(string key)
    {
        if (!_pages.TryGetValue(key, out var page)) key = "home";
        if (!_pages.TryGetValue(key, out page)) return;

        _navButtons = _navButtons.Length > 0 ? _navButtons : this.GetLogicalDescendants().OfType<Button>()
            .Where(b => b.Tag is string && b.Classes.Contains("navlarge")).ToArray();
        foreach (var b in _navButtons)
            b.Classes.Set("active", string.Equals(b.Tag as string, key, StringComparison.Ordinal));

        CurrentKey = key;
        _services.Ui.CurrentPageKey = key;
        PageHost.Content = page;
        if (page is IPage p)
        {
            _ = ActivateAsync(p);
        }
    }

    private async Task ActivateAsync(IPage page)
    {
        try { await page.OnActivatedAsync(); }
        catch { /* страница сама показывает ошибки */ }
    }

    private void OnOpened(object? sender, EventArgs e)
    {
        SyncInstanceCombo();
        var s = _services.Settings.Current;
        if (s.SaveWindowPlacement)
        {
            if (s.WindowWidth >= MinWidth && s.WindowHeight >= MinHeight)
            {
                Width = s.WindowWidth;
                Height = s.WindowHeight;
            }
            if (s.WindowMaximized) WindowState = WindowState.Maximized;
        }
    }

    private void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        var s = _services.Settings.Current;
        if (s.SaveWindowPlacement)
        {
            s.WindowMaximized = WindowState == WindowState.Maximized;
            if (WindowState == WindowState.Normal)
            {
                s.WindowWidth = Width;
                s.WindowHeight = Height;
            }
            _ = _services.Settings.SaveAsync();
        }
        else
        {
            _ = _services.Settings.SaveAsync();
        }
    }

    private void TitleBar_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        try { BeginMoveDrag(e); } catch { /* ignored */ }
    }

    private void TitleBar_DoubleTapped(object? sender, TappedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Min_Click(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Max_Click(object? sender, RoutedEventArgs e)
        => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object? sender, RoutedEventArgs e) => Close();

    private void InstanceCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_instanceChanging) return;
        if (InstanceCombo.SelectedItem is GameInstance inst)
            _ = ViewModel.SetSelectedInstanceAsync(inst);
    }

    public void SyncInstanceCombo()
    {
        _instanceChanging = true;
        try { InstanceCombo.SelectedItem = _services.Instances.Selected; }
        finally { _instanceChanging = false; }
    }
}

internal static class VisualTreeExtensions
{
    public static IEnumerable<Control> GetLogicalDescendants(this Control root)
    {
        foreach (var child in Avalonia.LogicalTree.LogicalExtensions.GetLogicalChildren(root))
        {
            if (child is Control c)
            {
                yield return c;
                foreach (var nested in c.GetLogicalDescendants()) yield return nested;
            }
        }
    }
}
