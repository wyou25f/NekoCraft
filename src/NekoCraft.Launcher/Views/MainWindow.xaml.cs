using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using NekoCraft.Launcher.Controls;
using NekoCraft.Launcher.Dialogs;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;
using NekoCraft.Launcher.ViewModels;

namespace NekoCraft.Launcher.Views;

public partial class MainWindow : Window
{
    private static readonly Dictionary<string, string> PageTitles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["home"] = "Играть",
        ["catalog"] = "Моды и сборки",
        ["skins"] = "Скины",
        ["instances"] = "Сборки",
        ["accounts"] = "Аккаунты",
        ["servers"] = "Серверы",
        ["console"] = "Консоль",
        ["settings"] = "Настройки"
    };

    private readonly AppServices _services;
    private readonly Dictionary<string, Control> _pages = new();
    private RadioButton[] _navButtons = Array.Empty<RadioButton>();
    private bool _instanceChanging;

    private ModalDialog? _activeDialog;
    private TaskCompletionSource<bool>? _modalClosed;
    private int _modalSession;

    public MainWindowViewModel ViewModel { get; }
    public AppServices Services => _services;
    public string CurrentKey { get; private set; } = "home";
    public Control? CurrentPageControl => PageHost.Content as Control;
    public bool IsModalOpen => _activeDialog is not null;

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
        SizeChanged += (_, _) =>
        {
            if (_activeDialog is not null)
                ModalContent.MaxHeight = Math.Max(320, Bounds.Height - 48);
        };
        AddHandler(KeyDownEvent, Global_KeyDown, RoutingStrategies.Tunnel);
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

    // ===== Модальный слой =====

    /// <summary>Показывает диалог в модальном слое поверх размытого контента и ждёт закрытия.</summary>
    public async Task ShowModalAsync(ModalDialog dialog)
    {
        if (_activeDialog is not null) await CloseModalAsync(immediate: true);

        var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _modalClosed = tcs;
        _activeDialog = dialog;
        dialog.CloseRequested += OnDialogCloseRequested;
        var session = ++_modalSession;

        ModalContent.Content = dialog;
        ModalContent.MaxHeight = Math.Max(320, Bounds.Height - 48);
        ModalContent.Opacity = 0;
        ModalContent.RenderTransform = TransformOperations.Parse("scale(0.96)");
        ModalBackdrop.Opacity = 0;
        ModalRoot.IsVisible = true;
        AppContent.IsHitTestVisible = false;
        AppContent.Effect = new BlurEffect { Radius = 20 };

        // Даём слою примениться, затем переводим свойства в открытое состояние — без keyframes и FillMode.
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Render);
        if (_modalSession != session || !ReferenceEquals(_activeDialog, dialog)) return;

        ModalBackdrop.Opacity = 1;
        ModalContent.Opacity = 1;
        ModalContent.RenderTransform = TransformOperations.Parse("scale(1)");
        dialog.RaiseShown();

        await tcs.Task;
    }

    private void OnDialogCloseRequested(object? sender, EventArgs e)
    {
        if (ReferenceEquals(sender, _activeDialog)) _ = CloseModalAsync();
    }

    /// <summary>Закрывает активный диалог, полностью убирая слой из отрисовки и hit-testing.</summary>
    public async Task CloseModalAsync(bool immediate = false)
    {
        var dialog = _activeDialog;
        if (dialog is null) return;
        _activeDialog = null;
        var tcs = _modalClosed;
        _modalClosed = null;
        dialog.CloseRequested -= OnDialogCloseRequested;
        var session = ++_modalSession;
        dialog.RaiseClosed();

        if (!immediate && ModalRoot.IsVisible)
        {
            ModalContent.Opacity = 0;
            ModalContent.RenderTransform = TransformOperations.Parse("scale(0.96)");
            ModalBackdrop.Opacity = 0;
            await Task.Delay(150);
        }

        if (_modalSession == session && _activeDialog is null)
        {
            ModalContent.Content = null;
            ModalRoot.IsVisible = false;
            AppContent.IsHitTestVisible = true;
            AppContent.Effect = null;
        }

        tcs?.TrySetResult(true);
    }

    private void ModalBackdrop_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_activeDialog is { CloseOnBackdrop: true } dialog)
        {
            e.Handled = true;
            dialog.Close();
        }
    }

    private void Global_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || _activeDialog is null) return;
        if (!_activeDialog.CloseOnEscape) return;
        e.Handled = true;
        _activeDialog.Close();
    }

    // ===== Навигация =====

    private void Nav_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string key }) NavTo(key);
    }

    public void NavTo(string key)
    {
        if (!_pages.TryGetValue(key, out var page)) key = "home";
        if (!_pages.TryGetValue(key, out page)) return;

        if (_navButtons.Length == 0)
            _navButtons = this.GetLogicalDescendants().OfType<RadioButton>()
                .Where(b => b.Tag is string && b.Classes.Contains("navlarge")).ToArray();
        foreach (var b in _navButtons)
        {
            var isActive = string.Equals(b.Tag as string, key, StringComparison.Ordinal);
            b.IsChecked = isActive;
            b.Classes.Set("active", isActive);
        }

        CurrentKey = key;
        _services.Ui.CurrentPageKey = key;
        HeaderTitle.Text = PageTitles.TryGetValue(key, out var title) ? title : "NekoCraft";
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

    // ===== Док: сборка и быстрые действия =====

    private void OpenInstanceFolder_Click(object? sender, RoutedEventArgs e)
    {
        var inst = _services.Instances.Selected;
        if (inst is null) { NavTo("instances"); return; }
        _services.Instances.EnsureFolders(inst);
        UIService.OpenFolder(inst.GameRoot);
    }

    private async void InstanceSettings_Click(object? sender, RoutedEventArgs e)
    {
        var inst = _services.Instances.Selected;
        if (inst is null) { NavTo("instances"); return; }
        try
        {
            await InstanceSettingsDialog.ShowAsync(this, _services, inst);
        }
        catch { /* диалог сам показывает ошибки */ }
        SyncInstanceCombo();
        ViewModel.RefreshAll();
    }

    // ===== Окно =====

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
