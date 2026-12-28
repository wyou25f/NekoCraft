using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Views;

public sealed class ConsoleLineVm
{
    public string Time { get; init; } = string.Empty;
    public string Prefix { get; init; } = string.Empty;
    public string Level { get; init; } = "INFO";
    public string Message { get; init; } = string.Empty;
    public ConsoleLineKind Kind { get; init; } = ConsoleLineKind.Info;
    public IBrush LevelBrush { get; init; } = Brushes.LightGray;
    public IBrush LevelSoftBrush { get; init; } = Brushes.Transparent;
    public IBrush LevelBorderBrush { get; init; } = Brushes.Transparent;
    public IBrush MessageBrush { get; init; } = Brushes.LightGray;
    public IBrush RowBrush { get; init; } = Brushes.Transparent;
    public bool HasPrefix => !string.IsNullOrEmpty(Prefix);

    public string PlainText => $"{Time} [{Level}] {Prefix}{Message}";
    public string SearchText { get; init; } = string.Empty;
}

public partial class ConsolePage : UserControl, IPage
{
    private sealed record FilterOption(string? InstanceId, string Label)
    {
        public override string ToString() => Label;
    }

    private const int MaxLines = 1000;
    private const string MonoFont = "Cascadia Mono,Consolas,monospace";

    private static readonly IBrush InfoBrush = new SolidColorBrush(Color.Parse("#7FB4E0"));
    private static readonly IBrush InfoSoft = new SolidColorBrush(Color.Parse("#1F7FB4E0"));
    private static readonly IBrush InfoBorder = new SolidColorBrush(Color.Parse("#557FB4E0"));
    private static readonly IBrush InfoText = new SolidColorBrush(Color.Parse("#D5DBE3"));
    private static readonly IBrush WarnBrush = new SolidColorBrush(Color.Parse("#E2A93B"));
    private static readonly IBrush WarnSoft = new SolidColorBrush(Color.Parse("#1FE2A93B"));
    private static readonly IBrush WarnBorder = new SolidColorBrush(Color.Parse("#55E2A93B"));
    private static readonly IBrush WarnText = new SolidColorBrush(Color.Parse("#F0D9A8"));
    private static readonly IBrush WarnRow = new SolidColorBrush(Color.Parse("#0FE2A93B"));
    private static readonly IBrush ErrorBrush = new SolidColorBrush(Color.Parse("#EE7B7B"));
    private static readonly IBrush ErrorSoft = new SolidColorBrush(Color.Parse("#1FEE7B7B"));
    private static readonly IBrush ErrorBorder = new SolidColorBrush(Color.Parse("#55EE7B7B"));
    private static readonly IBrush ErrorText = new SolidColorBrush(Color.Parse("#F6B8B8"));
    private static readonly IBrush ErrorRow = new SolidColorBrush(Color.Parse("#14EE7B7B"));
    private static readonly IBrush DebugBrush = new SolidColorBrush(Color.Parse("#A78BFA"));
    private static readonly IBrush DebugSoft = new SolidColorBrush(Color.Parse("#1FA78BFA"));
    private static readonly IBrush DebugBorder = new SolidColorBrush(Color.Parse("#55A78BFA"));
    private static readonly IBrush DebugText = new SolidColorBrush(Color.Parse("#CFC4FF"));
    private static readonly IBrush SystemBrush = new SolidColorBrush(Color.Parse("#4BE3B0"));
    private static readonly IBrush SystemSoft = new SolidColorBrush(Color.Parse("#1F4BE3B0"));
    private static readonly IBrush SystemBorder = new SolidColorBrush(Color.Parse("#554BE3B0"));
    private static readonly IBrush SystemText = new SolidColorBrush(Color.Parse("#A9DCCB"));
    private static readonly IBrush MutedBrush = new SolidColorBrush(Color.Parse("#8B93A1"));
    private static readonly IBrush LiveBrush = new SolidColorBrush(Color.Parse("#4BE3B0"));
    private static readonly IBrush IdleBrush = new SolidColorBrush(Color.Parse("#8B93A1"));
    private static readonly IBrush RowEven = new SolidColorBrush(Color.Parse("#08FFFFFF"));

    private readonly AppServices _services;
    private readonly ObservableCollection<ConsoleLineVm> _lines = new();
    private readonly List<ConsoleLineVm> _source = new();
    private readonly Button[] _levelButtons;
    private bool _ready;
    private string? _filterInstanceId;
    private string _levelFilter = "all";
    private string _search = string.Empty;
    private bool _follow = true;

    public ConsolePage() : this(App.Services) { }

    public ConsolePage(AppServices services)
    {
        _services = services;
        InitializeComponent();
        LinesList.ItemsSource = _lines;
        _levelButtons = this.GetLogicalDescendants().OfType<Button>()
            .Where(b => b.Tag is string tag && tag is "all" or "info" or "warn" or "error" or "debug")
            .ToArray();
        services.Console.LineAdded += OnLineAdded;
        services.Console.Cleared += OnCleared;
        services.Instances.CollectionChanged += (_, _) => Dispatcher.UIThread.Post(RebuildFilter);
        _ready = true;
        ShowLevelFilter("all");
        RebuildFilter();
        Reload();
    }

    public Task OnActivatedAsync()
    {
        RebuildFilter();
        Reload();
        return Task.CompletedTask;
    }

    public void FocusInstance(GameInstance? instance)
    {
        if (instance is null) return;
        _filterInstanceId = instance.Id;
        _ready = false;
        SelectFilterInCombo();
        _ready = true;
        Reload();
    }

    private void SelectFilterInCombo()
    {
        if (FilterCombo.ItemsSource is not IEnumerable<FilterOption> options) return;
        var index = 0;
        var i = 0;
        foreach (var option in options)
        {
            if (string.Equals(option.InstanceId, _filterInstanceId, StringComparison.Ordinal)) { index = i; break; }
            i++;
        }
        FilterCombo.SelectedIndex = index;
    }

    private void RebuildFilter()
    {
        _ready = false;
        var options = new List<FilterOption> { new(null, "Все сборки") };
        foreach (var inst in _services.Instances.Instances)
            options.Add(new FilterOption(inst.Id, inst.Name));
        if (_filterInstanceId is not null && options.All(o => o.InstanceId != _filterInstanceId))
            _filterInstanceId = null;
        FilterCombo.ItemsSource = options;
        SelectFilterInCombo();
        _ready = true;
    }

    private void Filter_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        if (FilterCombo.SelectedItem is FilterOption option)
        {
            _filterInstanceId = option.InstanceId;
            Reload();
        }
    }

    private bool MatchesInstance(ConsoleLine line)
        => _filterInstanceId is null || line.InstanceId == _filterInstanceId;

    private static bool IsDebugLine(ConsoleLine line)
    {
        if (line.Kind != ConsoleLineKind.Info) return false;
        var text = line.Text;
        return text.Contains("[DEBUG", StringComparison.OrdinalIgnoreCase)
            || text.Contains("/DEBUG", StringComparison.OrdinalIgnoreCase)
            || text.Contains(" DEBUG:", StringComparison.OrdinalIgnoreCase);
    }

    private ConsoleLineVm ToVm(ConsoleLine line, int index)
    {
        var name = _services.Instances.Instances.FirstOrDefault(i => i.Id == line.InstanceId)?.Name;
        var prefix = _filterInstanceId is null && !string.IsNullOrWhiteSpace(name) ? $"[{name}]" : string.Empty;
        var isDebug = IsDebugLine(line);
        string level;
        IBrush levelBrush, soft, border, message, row;
        if (isDebug)
        {
            level = "DEBUG"; levelBrush = DebugBrush; soft = DebugSoft; border = DebugBorder; message = DebugText;
            row = index % 2 == 0 ? RowEven : Brushes.Transparent;
        }
        else
        {
            switch (line.Kind)
            {
                case ConsoleLineKind.Error:
                    level = "ERROR"; levelBrush = ErrorBrush; soft = ErrorSoft; border = ErrorBorder;
                    message = ErrorText; row = ErrorRow; break;
                case ConsoleLineKind.Warning:
                    level = "WARN"; levelBrush = WarnBrush; soft = WarnSoft; border = WarnBorder;
                    message = WarnText; row = WarnRow; break;
                case ConsoleLineKind.System:
                    level = "SYS"; levelBrush = SystemBrush; soft = SystemSoft; border = SystemBorder;
                    message = SystemText; row = index % 2 == 0 ? RowEven : Brushes.Transparent; break;
                default:
                    level = "INFO"; levelBrush = InfoBrush; soft = InfoSoft; border = InfoBorder;
                    message = InfoText; row = index % 2 == 0 ? RowEven : Brushes.Transparent; break;
            }
        }
        return new ConsoleLineVm
        {
            Time = line.Time.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture),
            Prefix = prefix,
            Level = level,
            Message = line.Text,
            Kind = line.Kind,
            LevelBrush = levelBrush,
            LevelSoftBrush = soft,
            LevelBorderBrush = border,
            MessageBrush = message,
            RowBrush = row,
            SearchText = $"{line.Text} {prefix} {level}".ToLowerInvariant()
        };
    }

    private bool Passes(ConsoleLineVm vm)
    {
        var levelOk = _levelFilter switch
        {
            "info" => vm.Level == "INFO",
            "warn" => vm.Level == "WARN",
            "error" => vm.Level == "ERROR",
            "debug" => vm.Level == "DEBUG",
            _ => true
        };
        if (!levelOk) return false;
        return _search.Length == 0 || vm.SearchText.Contains(_search, StringComparison.Ordinal);
    }

    private void Reload()
    {
        _source.Clear();
        IEnumerable<ConsoleLine> lines;
        if (_filterInstanceId is null)
        {
            var all = new List<ConsoleLine>();
            foreach (var inst in _services.Instances.Instances)
                all.AddRange(_services.Console.Snapshot(inst.Id));
            lines = all.OrderBy(l => l.Time);
        }
        else
        {
            lines = _services.Console.Snapshot(_filterInstanceId);
        }
        var index = 0;
        foreach (var line in lines.TakeLast(MaxLines)) _source.Add(ToVm(line, index++));
        ApplyFilters(false);
    }

    private void ApplyFilters(bool scroll)
    {
        _lines.Clear();
        foreach (var vm in _source)
            if (Passes(vm)) _lines.Add(vm);
        UpdateCounts();
        if (scroll) ScrollToEnd();
    }

    private void UpdateCounts()
    {
        EmptyText.IsVisible = _lines.Count == 0;
        var info = 0; var warn = 0; var error = 0; var debug = 0;
        foreach (var vm in _lines)
        {
            switch (vm.Level)
            {
                case "INFO": info++; break;
                case "WARN": warn++; break;
                case "ERROR": error++; break;
                case "DEBUG": debug++; break;
            }
        }
        CountText.Text = $"Показано: {_lines.Count} из {_source.Count}";
        StatsText.Text = $"INFO {info} · WARN {warn} · ERROR {error} · DEBUG {debug}";
        var running = _services.Launch.IsGameRunning;
        LiveText.Text = running ? "Игра запущена" : "Ожидание";
        LiveDot.Fill = running ? LiveBrush : IdleBrush;
    }

    private void ScrollToEnd()
    {
        if (!_follow) return;
        Dispatcher.UIThread.Post(() => OutputScroll.ScrollToEnd(), DispatcherPriority.Background);
    }

    private void OnLineAdded(object? sender, ConsoleLine line)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (!MatchesInstance(line)) return;
            var vm = ToVm(line, _source.Count);
            _source.Add(vm);
            if (_source.Count > MaxLines)
            {
                var old = _source[0];
                _source.RemoveAt(0);
                _lines.Remove(old);
            }
            if (Passes(vm))
            {
                _lines.Add(vm);
                while (_lines.Count > MaxLines) _lines.RemoveAt(0);
            }
            UpdateCounts();
            ScrollToEnd();
        });
    }

    private void OnCleared(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(Reload);
    }

    private void Search_TextChanged(object? sender, TextChangedEventArgs e)
    {
        if (!_ready) return;
        _search = SearchBox.Text?.Trim().ToLowerInvariant() ?? string.Empty;
        ApplyFilters(false);
    }

    private void ShowLevelFilter(string key)
    {
        _levelFilter = key;
        foreach (var button in _levelButtons)
            button.Classes.Set("active", string.Equals(button.Tag as string, key, StringComparison.Ordinal));
    }

    private void Level_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key } || key == _levelFilter) return;
        ShowLevelFilter(key);
        ApplyFilters(true);
    }

    private void AutoScroll_Click(object? sender, RoutedEventArgs e)
    {
        _follow = AutoScrollSwitch.IsChecked == true;
        if (_follow) ScrollToEnd();
    }

    private string BuildVisibleLog()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"NekoCraft log · {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        foreach (var line in _lines) sb.AppendLine(line.PlainText);
        return sb.ToString();
    }

    private async void Copy_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is not null) await clipboard.SetTextAsync(BuildVisibleLog());
            _services.Ui.ShowToast("Лог скопирован", $"Строк: {_lines.Count}", ToastKind.Success);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось скопировать", ex.Message, ToastKind.Error);
        }
    }

    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
            if (storage is null) return;
            var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Сохранить лог",
                SuggestedFileName = $"nekocraft-log-{DateTime.Now:yyyyMMdd-HHmmss}.log",
                DefaultExtension = "log",
                FileTypeChoices = new[]
                {
                    new FilePickerFileType("Лог-файл") { Patterns = new[] { "*.log", "*.txt" } }
                }
            });
            if (file is null) return;
            await File.WriteAllTextAsync(file.Path.LocalPath, BuildVisibleLog(), Encoding.UTF8);
            _services.Ui.ShowToast("Лог сохранён", file.Name, ToastKind.Success);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось сохранить лог", ex.Message, ToastKind.Error);
        }
    }

    private async void Clear_Click(object? sender, RoutedEventArgs e)
    {
        if (_services.Launch.IsGameRunning)
        {
            var ok = await _services.Ui.ConfirmAsync("Очистить консоль?", "Игра ещё запущена — новые строки продолжат появляться.", "Очистить", danger: false);
            if (!ok) return;
        }
        _services.Console.Clear(_filterInstanceId);
        _source.Clear();
        _lines.Clear();
        UpdateCounts();
    }
}
