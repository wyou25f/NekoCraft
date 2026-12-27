using System.Collections.ObjectModel;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;
using NekoCraft.Launcher.Theme;
using NekoCraft.Launcher.Views;

namespace NekoCraft.Launcher.ViewModels;

public sealed class ToastItem
{
    public string Title { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public string Glyph { get; init; } = "i";
    public IBrush Accent { get; init; } = Brushes.White;
    public IBrush Background { get; init; } = Brushes.Black;
}

public sealed partial class MainWindowViewModel : ObservableObject
{
    private readonly AppServices _services;

    public AppServices Services => _services;
    public ObservableCollection<GameInstance> Instances => _services.Instances.Instances;
    public ObservableCollection<ToastItem> Toasts { get; } = new();

    [ObservableProperty] private GameInstance? _selectedInstance;
    [ObservableProperty] private string _selectedInstanceName = "Нет сборки";
    [ObservableProperty] private string _selectedInstanceSubtitle = "Создайте сборку, чтобы начать";
    [ObservableProperty] private string _ramText = "ОЗУ 4 ГБ";
    [ObservableProperty] private double _ramPercent = 50;
    [ObservableProperty] private string _playButtonText = "ИГРАТЬ";
    [ObservableProperty] private bool _canPlay = true;
    [ObservableProperty] private string _statusText = string.Empty;
    [ObservableProperty] private bool _isJobVisible;
    [ObservableProperty] private bool _isJobIndeterminate;
    [ObservableProperty] private string _jobTitle = string.Empty;
    [ObservableProperty] private string _jobDetail = string.Empty;
    [ObservableProperty] private double _jobProgress;
    [ObservableProperty] private string _jobPercent = string.Empty;
    [ObservableProperty] private bool _canCancelJob;
    [ObservableProperty] private string _accountInitial = "?";
    [ObservableProperty] private string _accountName = "Гость";
    [ObservableProperty] private string _accountKind = "офлайн-профиль";
    [ObservableProperty] private IBrush _accountBrush = Brushes.Gray;
    [ObservableProperty] private string _accountBadge = "ОФЛАЙН";
    [ObservableProperty] private bool _hasInstance;

    public MainWindowViewModel(AppServices services)
    {
        _services = services;
        services.Accounts.Changed += (_, _) => Post(RefreshAccount);
        services.Instances.SelectionChanged += (_, _) => Post(RefreshInstance);
        services.Instances.CollectionChanged += (_, _) => Post(RefreshInstance);
        services.Settings.Changed += (_, _) => Post(RefreshMemory);
        services.Profile.Changed += (_, _) => Post(RefreshAccount);
        services.Downloads.ActiveJobChanged += (_, _) => Post(RefreshJob);
        services.Downloads.Updated += (_, _) => Post(RefreshJob);
        services.Launch.GameStarted += (_, _) => Post(RefreshPlayState);
        services.Launch.GameExited += (_, _) => Post(RefreshPlayState);
        RefreshAll();
    }

    private static void Post(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) action();
        else Dispatcher.UIThread.Post(action);
    }

    public void RefreshAll()
    {
        RefreshInstance();
        RefreshMemory();
        RefreshAccount();
        RefreshJob();
        RefreshPlayState();
    }

    [RelayCommand]
    private async Task PlayAsync()
    {
        if (_services.Launch.IsGameRunning)
        {
            _services.Ui.Navigate("console");
            return;
        }
        await _services.Launcher.PlaySelectedAsync();
        RefreshPlayState();
    }

    [RelayCommand]
    private void CancelJob() => _services.Downloads.CancelActive();

    [RelayCommand]
    private void OpenInstance() => _services.Ui.Navigate("instances");

    [RelayCommand]
    private void OpenAccounts() => _services.Ui.Navigate("accounts");

    public async Task SetSelectedInstanceAsync(GameInstance value)
    {
        if (value is null || ReferenceEquals(_services.Instances.Selected, value)) return;
        _services.Instances.Selected = value;
        _services.Settings.Current.LastSelectedInstanceId = value.Id;
        try { await _services.Instances.SaveAsync(); } catch { /* ignored */ }
        try { await _services.Settings.SaveAsync(); } catch { /* ignored */ }
    }

    private void RefreshInstance()
    {
        var inst = _services.Instances.Selected;
        SelectedInstance = inst;
        HasInstance = inst is not null;
        SelectedInstanceName = inst?.Name ?? "Нет сборки";
        SelectedInstanceSubtitle = inst is null ? "Создайте сборку, чтобы начать" : inst.FullVersionText;
        RefreshMemory();
        RefreshPlayState();
    }

    private void RefreshMemory()
    {
        var inst = _services.Instances.Selected;
        var mb = _services.Settings.EffectiveMemory(inst);
        RamText = mb >= 1024 ? $"ОЗУ {mb / 1024d:0.#} ГБ" : $"ОЗУ {mb} МБ";
        var max = Math.Max(HardwareInfo.MaxMemoryMb, mb);
        RamPercent = max <= 0 ? 0 : Math.Clamp(mb / (double)max * 100d, 4, 100);
    }

    private void RefreshAccount()
    {
        var account = _services.Accounts.Active;
        var accent = ThemeService.ColorOf(_services.Settings.Current.AccentName);
        if (account is null)
        {
            AccountInitial = "?";
            AccountName = _services.Settings.SafeNickname();
            AccountKind = "офлайн-профиль";
            AccountBadge = "ОФЛАЙН";
            AccountBrush = new SolidColorBrush(accent);
            return;
        }
        AccountInitial = account.Initial;
        AccountName = account.Name;
        AccountKind = account.Kind switch
        {
            Models.AccountKind.Microsoft => "Microsoft-аккаунт",
            Models.AccountKind.ElyBy => "Ely.by · online",
            _ => "офлайн-профиль"
        };
        AccountBadge = account.Kind switch
        {
            Models.AccountKind.Microsoft => "MICROSOFT",
            Models.AccountKind.ElyBy => "ELY.BY",
            _ => "ОФЛАЙН"
        };
        AccountBrush = account.Kind switch
        {
            Models.AccountKind.Microsoft => new SolidColorBrush(Color.Parse("#3E8ED0")),
            Models.AccountKind.ElyBy => new SolidColorBrush(Color.Parse("#12936B")),
            _ => new SolidColorBrush(accent)
        };
    }

    private void RefreshJob()
    {
        var job = _services.Downloads.ActiveJob;
        if (job is null || !job.IsRunning)
        {
            IsJobVisible = false;
            CanCancelJob = false;
            StatusText = string.Empty;
            RefreshPlayState();
            return;
        }
        IsJobVisible = true;
        JobTitle = job.Title;
        JobDetail = job.DetailText;
        IsJobIndeterminate = job.IsIndeterminate;
        JobProgress = job.ProgressValue;
        JobPercent = job.PercentText;
        CanCancelJob = job.CanCancel;
        StatusText = job.StatusText;
        RefreshPlayState();
    }

    private void RefreshPlayState()
    {
        var running = _services.Launch.IsGameRunning;
        var downloading = _services.Downloads.ActiveJob is { IsRunning: true };
        var hasInstance = _services.Instances.Selected is not null;
        PlayButtonText = running ? "ЗАПУЩЕНО" : "ИГРАТЬ";
        CanPlay = hasInstance && !downloading;
    }

    public void ShowToast(string title, string message, ToastKind kind)
    {
        Post(() =>
        {
            var (glyph, brush, bg) = kind switch
            {
                ToastKind.Success => ("✓", ThemeService.ColorOf(_services.Settings.Current.AccentName), Color.Parse("#1B2721")),
                ToastKind.Warning => ("!", Color.Parse("#E2A93B"), Color.Parse("#2A2418")),
                ToastKind.Error => ("×", Color.Parse("#E66A6A"), Color.Parse("#2C1B1E")),
                _ => ("i", Color.Parse("#9DA7B5"), Color.Parse("#1B1F26"))
            };
            var item = new ToastItem
            {
                Title = title,
                Message = message,
                Glyph = glyph,
                Accent = new SolidColorBrush(brush),
                Background = new SolidColorBrush(bg)
            };
            Toasts.Insert(0, item);
            while (Toasts.Count > 4) Toasts.RemoveAt(Toasts.Count - 1);
            _ = RemoveToastLaterAsync(item);
        });
    }

    private async Task RemoveToastLaterAsync(ToastItem item)
    {
        await Task.Delay(5200);
        Post(() => Toasts.Remove(item));
    }
}
