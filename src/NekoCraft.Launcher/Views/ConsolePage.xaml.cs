using System.Collections.ObjectModel;
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Views;

public sealed class ConsoleLineVm
{
    public string Text { get; init; } = string.Empty;
    public IBrush Brush { get; init; } = Brushes.LightGray;
}

public partial class ConsolePage : UserControl, IPage
{
    private sealed record FilterOption(string? InstanceId, string Label)
    {
        public override string ToString() => Label;
    }

    private readonly AppServices _services;
    private readonly ObservableCollection<ConsoleLineVm> _lines = new();
    private bool _ready;
    private string? _filterInstanceId;
    private bool _follow = true;

    public ConsolePage() : this(App.Services) { }

    public ConsolePage(AppServices services)
    {
        _services = services;
        InitializeComponent();
        LinesList.ItemsSource = _lines;
        services.Console.LineAdded += OnLineAdded;
        services.Console.Cleared += OnCleared;
        services.Instances.CollectionChanged += (_, _) => Dispatcher.UIThread.Post(RebuildFilter);
        _ready = true;
        RebuildFilter();
        Reload();
    }

    public Task OnActivatedAsync()
    {
        RebuildFilter();
        Reload();
        return Task.CompletedTask;
    }

    public void FocusInstance(Models.GameInstance? instance)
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

    private bool Matches(ConsoleLine line) => _filterInstanceId is null || line.InstanceId == _filterInstanceId;

    private static IBrush BrushFor(ConsoleLineKind kind) => kind switch
    {
        ConsoleLineKind.Warning => new SolidColorBrush(Color.Parse("#E2A93B")),
        ConsoleLineKind.Error => new SolidColorBrush(Color.Parse("#EE7B7B")),
        ConsoleLineKind.System => new SolidColorBrush(Color.Parse("#7FB4E0")),
        _ => new SolidColorBrush(Color.Parse("#D5DBE3"))
    };

    private ConsoleLineVm ToVm(ConsoleLine line)
    {
        var name = _services.Instances.Instances.FirstOrDefault(i => i.Id == line.InstanceId)?.Name;
        var prefix = _filterInstanceId is null && !string.IsNullOrWhiteSpace(name) ? $"[{name}] " : string.Empty;
        return new ConsoleLineVm
        {
            Text = $"{line.Time.ToLocalTime():HH:mm:ss}  {prefix}{line.Text}",
            Brush = BrushFor(line.Kind)
        };
    }

    private void Reload()
    {
        _lines.Clear();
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
        foreach (var line in lines.TakeLast(1000)) _lines.Add(ToVm(line));
        UpdateCounts();
        ScrollToEnd();
    }

    private void UpdateCounts()
    {
        EmptyText.IsVisible = _lines.Count == 0;
        CountText.Text = $"Строк: {_lines.Count}";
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
            if (!Matches(line)) return;
            _lines.Add(ToVm(line));
            while (_lines.Count > 1000) _lines.RemoveAt(0);
            UpdateCounts();
            ScrollToEnd();
        });
    }

    private void OnCleared(object? sender, EventArgs e)
    {
        Dispatcher.UIThread.Post(() => { _lines.Clear(); UpdateCounts(); });
    }

    private async void Copy_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var sb = new StringBuilder();
            foreach (var line in _lines) sb.AppendLine(line.Text);
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is not null) await clipboard.SetTextAsync(sb.ToString());
            _services.Ui.ShowToast("Консоль скопирована", $"Строк: {_lines.Count}", ToastKind.Success);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось скопировать", ex.Message, ToastKind.Error);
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
        _lines.Clear();
        UpdateCounts();
    }
}
