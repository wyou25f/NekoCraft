using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;
using NekoCraft.Launcher.Theme;

namespace NekoCraft.Launcher.Pages;

public partial class ConsolePage : UserControl
{
    private const int MaxRows = 3000;
    private readonly AppServices _services;
    private readonly ObservableCollection<ConsoleLine> _rows = new();
    private GameInstance? _instance;
    private string _query = string.Empty;
    private bool _errorsOnly;
    private bool _autoScroll = true;
    private bool _updatingSelection;
    private bool _subscribed;

    public ConsolePage(AppServices services)
    {
        _services = services;
        InitializeComponent();
        LogList.ItemsSource = _rows;

        _services.Console.LineAdded += OnLineAdded;
        _services.Console.Cleared += OnConsoleCleared;
        _services.Launch.GameStarted += OnGameStarted;
        _services.Launch.GameExited += OnGameExited;
        _services.Instances.CollectionChanged += OnInstancesChanged;
        _services.Instances.SelectionChanged += OnSelectionChanged;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;

        RefreshInstances();
    }

    public void FocusInstance(GameInstance instance)
    {
        RefreshInstances();
        _updatingSelection = true;
        InstanceCombo.SelectedItem = _services.Instances.Instances
            .FirstOrDefault(i => string.Equals(i.Id, instance.Id, StringComparison.Ordinal));
        _updatingSelection = false;
        LoadInstance(InstanceCombo.SelectedItem as GameInstance ?? instance);
        UpdateRunState();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_subscribed)
        {
            _subscribed = true;
            ScrollToEnd();
        }
        UpdateRunState();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        // Страница кэшируется и продолжает получать строки в фоне.
        _subscribed = false;
    }

    private void RefreshInstances()
    {
        if (InstanceCombo is null) return;
        InstanceCombo.ItemsSource = _services.Instances.Instances;
        if (_instance is null || !_services.Instances.Instances.Contains(_instance))
        {
            _updatingSelection = true;
            InstanceCombo.SelectedItem = _services.Instances.Selected
                                         ?? _services.Instances.Instances.FirstOrDefault();
            _updatingSelection = false;
        }
        else if (!ReferenceEquals(InstanceCombo.SelectedItem, _instance))
        {
            _updatingSelection = true;
            InstanceCombo.SelectedItem = _instance;
            _updatingSelection = false;
        }

        if (_instance is null)
            LoadInstance(InstanceCombo.SelectedItem as GameInstance);
        UpdatePlayButton();
    }

    private void LoadInstance(GameInstance? instance)
    {
        _instance = instance;
        _rows.Clear();
        if (instance is not null)
        {
            foreach (var line in _services.Console.Snapshot(instance.Id))
                if (Matches(line)) _rows.Add(line);
        }
        TrimRows();
        UpdateEmptyState();
        UpdateRunState();
        UpdatePlayButton();
        ScrollToEnd();
    }

    private bool Matches(ConsoleLine line)
    {
        if (_errorsOnly && line.Kind is not (ConsoleLineKind.Error or ConsoleLineKind.Warning)) return false;
        if (_query.Length == 0) return true;
        return line.Text.Contains(_query, StringComparison.OrdinalIgnoreCase);
    }

    private void OnLineAdded(object? sender, ConsoleLine line)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (_instance is null || !string.Equals(line.InstanceId, _instance.Id, StringComparison.Ordinal))
                return;
            if (!Matches(line)) return;
            _rows.Add(line);
            TrimRows();
            UpdateEmptyState();
            UpdateCounts();
            if (_autoScroll) ScrollToEnd();
        }));
    }

    private void OnConsoleCleared(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (_instance is null) return;
            _rows.Clear();
            UpdateEmptyState();
            UpdateCounts();
        }));
    }

    private void OnGameStarted(object? sender, GameStartedEventArgs e)
        => Dispatcher.BeginInvoke(new Action(UpdateRunState));

    private void OnGameExited(object? sender, GameExitedEventArgs e)
        => Dispatcher.BeginInvoke(new Action(() =>
        {
            UpdateRunState();
            UpdatePlayButton();
        }));

    private void OnInstancesChanged(object? sender, EventArgs e)
        => Dispatcher.BeginInvoke(new Action(() =>
        {
            var currentMissing = _instance is not null && !_services.Instances.Instances.Contains(_instance);
            if (currentMissing) _instance = null;
            RefreshInstances();
            if (_instance is null)
            {
                _instance = InstanceCombo.SelectedItem as GameInstance;
                LoadInstance(_instance);
            }
        }));

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        if (_updatingSelection) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            var selected = _services.Instances.Selected;
            if (selected is null || _instance?.Id == selected.Id) return;
            _updatingSelection = true;
            InstanceCombo.SelectedItem = selected;
            _updatingSelection = false;
            LoadInstance(selected);
        }));
    }

    private void InstanceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updatingSelection) return;
        var instance = InstanceCombo.SelectedItem as GameInstance;
        if (ReferenceEquals(instance, _instance)) return;
        LoadInstance(instance);
        if (instance is not null) _services.Instances.Selected = instance;
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        var query = SearchBox.Text.Trim();
        if (string.Equals(query, _query, StringComparison.Ordinal)) return;
        _query = query;
        Rebuild();
    }

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        _errorsOnly = ErrorsOnlyCheck.IsChecked == true;
        Rebuild();
    }

    private void AutoScroll_Changed(object sender, RoutedEventArgs e)
    {
        _autoScroll = AutoScrollCheck.IsChecked == true;
        if (_autoScroll) ScrollToEnd();
    }

    private void Rebuild()
    {
        if (_instance is null)
        {
            _rows.Clear();
            UpdateEmptyState();
            return;
        }
        var snapshot = _services.Console.Snapshot(_instance.Id);
        _rows.Clear();
        foreach (var line in snapshot)
            if (Matches(line)) _rows.Add(line);
        TrimRows();
        UpdateEmptyState();
        ScrollToEnd();
    }

    private void TrimRows()
    {
        while (_rows.Count > MaxRows) _rows.RemoveAt(0);
        UpdateCounts();
    }

    private void UpdateCounts()
    {
        if (CountText is null) return;
        var errors = _rows.Count(l => l.Kind == ConsoleLineKind.Error);
        var rows = Plural(_rows.Count, "строка", "строки", "строк");
        CountText.Text = errors == 0
            ? rows
            : $"{rows} · {Plural(errors, "ошибка", "ошибки", "ошибок")}";
    }

    private static string Plural(int count, string one, string few, string many)
    {
        var mod100 = count % 100;
        var mod10 = count % 10;
        var word = mod100 is >= 11 and <= 14
            ? many
            : mod10 switch
            {
                1 => one,
                2 or 3 or 4 => few,
                _ => many
            };
        return $"{count} {word}";
    }

    private void UpdateEmptyState()
    {
        if (EmptyPanel is null) return;
        EmptyPanel.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        LogList.Visibility = _rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateRunState()
    {
        if (RunStateText is null) return;
        var running = _instance is not null && _services.Launch.IsRunning(_instance);
        RunDot.Fill = (Brush)FindResource(running ? "SuccessBrush" : "TextMutedBrush");
        RunStateText.Text = running ? "Игра запущена" : "Ожидание";
        RunStateText.Foreground = (Brush)FindResource(running ? "SuccessBrush" : "TextSecondaryBrush");
        InstanceHintText.Text = _instance is null
            ? "Нет выбранной сборки"
            : $"{_instance.Name} · {_instance.FullVersionText}" +
              (running ? " · вывод обновляется в реальном времени" : " · консоль хранит последние 6000 строк");
        UpdatePlayButton();
    }

    private void UpdatePlayButton()
    {
        if (PlayButton is null) return;
        var running = _instance is not null && _services.Launch.IsRunning(_instance);
        PlayButton.IsEnabled = _instance is not null && !running;
        PlayButtonText.Text = running ? "Игра запущена" : "Запустить";
    }

    private void ScrollToEnd()
    {
        if (_rows.Count == 0) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            try { LogList.ScrollIntoView(_rows[^1]); }
            catch { /* список уже перестроен */ }
        }));
    }

    private async void Play_Click(object sender, RoutedEventArgs e)
    {
        if (_instance is not { } instance) return;
        PlayButton.IsEnabled = false;
        try
        {
            await _services.Launcher.PlayAsync(instance);
        }
        finally
        {
            UpdateRunState();
        }
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (_instance is null) return;
        _services.Console.Clear(_instance.Id);
        _services.Ui.ShowToast("Консоль очищена", $"Вывод сборки «{_instance.Name}» скрыт.", ToastKind.Info);
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (_rows.Count == 0)
        {
            _services.Ui.ShowToast("Нечего копировать", "Консоль пока пуста.", ToastKind.Info);
            return;
        }
        var text = string.Join(Environment.NewLine,
            _rows.Select(l => $"[{l.Time:HH:mm:ss}] {l.Text}"));
        try
        {
            Clipboard.SetText(text);
            _services.Ui.ShowToast("Лог скопирован", $"Строк: {_rows.Count}.", ToastKind.Success);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось скопировать", ex.Message, ToastKind.Error);
        }
    }

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        if (_instance is null) return;
        var path = Path.Combine(_instance.LogsDirectory, "latest.log");
        try
        {
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
                return;
            }
            UIService.OpenFolder(_instance.LogsDirectory);
            _services.Ui.ShowToast("latest.log ещё нет",
                "Файл появится после первого запуска Minecraft. Открыли папку logs.", ToastKind.Info);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось открыть лог", ex.Message, ToastKind.Error);
        }
    }
}
