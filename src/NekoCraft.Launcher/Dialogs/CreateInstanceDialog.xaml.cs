using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Dialogs;

public partial class CreateInstanceDialog : Controls.DialogBase
{
    private readonly AppServices _services;
    private CancellationTokenSource? _loaderCts;
    private bool _initializing = true;
    private bool _rebuildingChips;
    private bool _loaded;
    private bool _busy;
    private bool _availabilityLoading;
    private LoaderAvailability? _availability;
    private LoaderKind _loader = LoaderKind.Vanilla;
    private int _iconStyle;
    private IReadOnlyList<OptiFineVersion>? _optiFineVersions;
    private string? _optiFineVersionsFor;
    private string? _optiFineSpec;
    private CancellationTokenSource? _optiFineCts;

    public CreateInstanceDialog(AppServices services)
    {
        _services = services;
        InitializeComponent();

        _iconStyle = _services.Instances.Instances.Count % 5;
        SetIcon(_iconStyle);
        NameBox.Text = $"Сборка {_services.Instances.Instances.Count + 1}";

        var memory = new List<MemoryOption> { new("Как в лаунчере", null) };
        foreach (var gb in new[] { 2, 3, 4, 6, 8, 12, 16 })
        {
            var mb = gb * 1024;
            if (mb <= HardwareInfo.MaxMemoryMb) memory.Add(new MemoryOption($"{gb} ГБ", mb));
        }
        MemoryCombo.ItemsSource = memory;
        MemoryCombo.SelectedIndex = 0;

        _initializing = false;
        Loaded += OnLoaded;
        Unloaded += (_, _) =>
        {
            _loaderCts?.Cancel();
            _optiFineCts?.Cancel();
        };
        BuildLoaderChips(null);
        RenderCheckingStatus();
        UpdateLoaderState();
        UpdateCreateState();
    }

    public override bool CloseOnScrimClick => false;

    /// <summary>Для скриншотов: выбрать версию и дождаться честной проверки загрузчиков.</summary>
    public void PreviewVersion(string version)
    {
        if (GameVersionCombo.ItemsSource is not IEnumerable<GameVersionInfo> versions) return;
        var target = versions.FirstOrDefault(v => string.Equals(v.Id, version, StringComparison.OrdinalIgnoreCase));
        if (target is not null) GameVersionCombo.SelectedItem = target;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_loaded) return;
        _loaded = true;
        _initializing = true;
        try
        {
            var releases = await _services.Meta.GetReleasesAsync();
            if (IsFinished) return;
            GameVersionCombo.ItemsSource = releases;
            GameVersionCombo.SelectedIndex = releases.Count > 0 ? 0 : -1;
        }
        catch (Exception ex)
        {
            var fallback = _services.Instances.Instances
                .Select(i => i.MinecraftVersion)
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Distinct()
                .Select(v => new GameVersionInfo(v, "release", "", DateTime.Today))
                .ToList();
            if (fallback.Count == 0)
                fallback.Add(new GameVersionInfo("1.21.4", "release", "", DateTime.Today));
            GameVersionCombo.ItemsSource = fallback;
            GameVersionCombo.SelectedIndex = 0;
            ShowError("Не удалось получить список версий: " + Fmt.WithoutCodes(ex.Message));
        }
        finally
        {
            _initializing = false;
        }

        await RefreshLoaderAvailabilityAsync();
    }

    private void SetIcon(int index)
    {
        var buttons = new[] { Icon0, Icon1, Icon2, Icon3, Icon4 };
        if (index < 0 || index >= buttons.Length) return;
        buttons[index].IsChecked = true;
    }

    private void Icon_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string tag } && int.TryParse(tag, out var index))
            _iconStyle = Math.Clamp(index, 0, 4);
    }

    private void Loader_Checked(object sender, RoutedEventArgs e)
    {
        if (_initializing || _rebuildingChips) return;
        if (sender is not RadioButton { Tag: LoaderKind kind } || _loader == kind) return;
        _loader = kind;
        FillLoaderVersion();
        UpdateLoaderState();
        UpdateCreateState();
    }

    private void BuildLoaderChips(LoaderAvailability? availability)
    {
        _rebuildingChips = true;
        try
        {
            LoaderChips.Children.Clear();
            var options = availability?.Options.Where(o => o.IsAvailable).ToList()
                          ?? new List<LoaderOption>();
            if (options.All(o => o.Kind != LoaderKind.Vanilla))
                options.Insert(0, new LoaderOption(LoaderKind.Vanilla, "Vanilla", true, null, "Без загрузчика", null));

            foreach (var option in options)
            {
                var chip = new RadioButton
                {
                    Style = (Style)FindResource("ChipToggleStyle"),
                    Content = option.Name,
                    Tag = option.Kind,
                    GroupName = "loader",
                    Height = 30,
                    Margin = option.Kind == options[^1].Kind ? new Thickness(0) : new Thickness(0, 0, 4, 0),
                    IsChecked = option.Kind == _loader
                };
                chip.Checked += Loader_Checked;
                LoaderChips.Children.Add(chip);
            }
        }
        finally
        {
            _rebuildingChips = false;
        }
    }

    private void FillLoaderVersion()
    {
        if (_loader == LoaderKind.Vanilla) return;
        var option = _availability?.Get(_loader);
        if (option is { IsAvailable: true, Version: { Length: > 0 } version })
            LoaderVersionBox.Text = version;
    }

    private void UpdateLoaderState()
    {
        if (LoaderVersionBox is null) return;
        var vanilla = _loader == LoaderKind.Vanilla;
        LoaderVersionBox.IsEnabled = !vanilla;
        LoaderVersionBox.IsReadOnly = _loader != LoaderKind.Forge;

        if (vanilla)
        {
            LoaderVersionBox.Text = string.Empty;
            LoaderVersionHint.Text = "Vanilla не использует загрузчик.";
            OptiFinePickerPanel.Visibility = Visibility.Collapsed;
            return;
        }

        FillLoaderVersion();
        var option = _availability?.Get(_loader);
        var preview = option is { IsPreview: true };
        var forgeOptiFine = _loader == LoaderKind.ForgeOptiFine;
        OptiFinePickerPanel.Visibility = forgeOptiFine ? Visibility.Visible : Visibility.Collapsed;

        if (forgeOptiFine)
        {
            if (_optiFineVersionsFor != SelectedVersion?.Id)
                _ = LoadOptiFineVersionsAsync();
            LoaderVersionHint.Text = option is { IsAvailable: true }
                ? $"{option.VersionLabel}. OptiFine подключается как мод Forge; версию можно выбрать ниже."
                : "Для этой версии нет одновременно Forge и OptiFine.";
            return;
        }

        LoaderVersionHint.Text = _loader switch
        {
            LoaderKind.Forge => option is { IsAvailable: true }
                ? $"{option.VersionLabel}. Можно указать другую версию Forge вручную."
                : "Forge недоступен для этой версии Minecraft.",
            LoaderKind.NeoForge => option is { IsAvailable: true }
                ? $"{option.VersionLabel}. Установщик NeoForge скачает библиотеки при первом запуске."
                : "NeoForge не выпускал стабильную версию для этой версии Minecraft.",
            LoaderKind.Fabric => option is { IsAvailable: true }
                ? $"Стабильная версия Fabric Loader. Изменить нельзя."
                : "Fabric не поддерживает эту версию Minecraft.",
            LoaderKind.OptiFine => option is { IsAvailable: true }
                ? preview
                    ? $"{option.VersionLabel}. Предварительная сборка — может быть нестабильной."
                    : $"{option.VersionLabel}. Графика и шейдеры; моды требуют Forge или Fabric."
                : "OptiFine не выпускался для этой версии Minecraft.",
            _ => string.Empty
        };
    }

    private async Task LoadOptiFineVersionsAsync()
    {
        var mc = SelectedVersion?.Id;
        if (string.IsNullOrWhiteSpace(mc) || _optiFineVersionsFor == mc) return;

        _optiFineCts?.Cancel();
        _optiFineCts?.Dispose();
        _optiFineCts = null;
        _optiFineVersions = null;
        _optiFineVersionsFor = mc;
        _optiFineSpec = null;
        OptiFineVersionCombo.ItemsSource = null;
        OptiFineVersionCombo.IsEnabled = false;
        UpdateCreateState();

        var cts = new CancellationTokenSource();
        _optiFineCts = cts;
        try
        {
            var versions = await _services.Meta.GetOptiFineVersionsAsync(mc, cts.Token);
            if (cts.IsCancellationRequested || IsFinished || _optiFineVersionsFor != mc) return;

            _optiFineVersions = versions
                .OrderBy(v => v.IsPreview ? 1 : 0)
                .ThenBy(v => v.DisplayName, StringComparer.OrdinalIgnoreCase)
                .ToList();
            OptiFineVersionCombo.ItemsSource = _optiFineVersions;
            OptiFineVersionCombo.IsEnabled = _optiFineVersions.Count > 0;

            var bestSpec = _availability?.Get(LoaderKind.OptiFine).Version;
            var best = _optiFineVersions.FirstOrDefault(v => string.Equals(v.Spec, bestSpec, StringComparison.OrdinalIgnoreCase))
                       ?? _optiFineVersions.FirstOrDefault(v => !v.IsPreview)
                       ?? _optiFineVersions.FirstOrDefault();
            if (best is not null)
            {
                OptiFineVersionCombo.SelectedItem = best;
                _optiFineSpec = best.Spec;
            }
        }
        catch (OperationCanceledException)
        {
            /* диалог закрыт или версия сменилась */
            _optiFineVersionsFor = null;
        }
        catch (Exception ex)
        {
            if (cts.IsCancellationRequested || IsFinished) return;
            _optiFineVersionsFor = null;
            LoaderVersionHint.Text = "Не удалось получить версии OptiFine: " + Fmt.WithoutCodes(ex.Message);
        }
        finally
        {
            if (!cts.IsCancellationRequested)
            {
                if (_optiFineVersions is null) _optiFineVersionsFor = null;
                UpdateCreateState();
            }
        }
    }

    private void OptiFineVersionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        _optiFineSpec = (OptiFineVersionCombo.SelectedItem as OptiFineVersion)?.Spec;
        UpdateCreateState();
    }

    private GameVersionInfo? SelectedVersion => GameVersionCombo.SelectedItem as GameVersionInfo;

    private async Task RefreshLoaderAvailabilityAsync(LoaderKind? keep = null)
    {
        _loaderCts?.Cancel();
        _loaderCts?.Dispose();
        _loaderCts = null;

        var version = SelectedVersion;
        if (version is null)
        {
            _availability = null;
            _availabilityLoading = false;
            BuildLoaderChips(null);
            RenderCheckingStatus();
            UpdateCreateState();
            return;
        }

        var requested = keep ?? _loader;
        var cts = new CancellationTokenSource();
        _loaderCts = cts;
        _availability = null;
        _availabilityLoading = true;
        _loader = LoaderKind.Vanilla;
        LoaderVersionBox.Text = string.Empty;
        _optiFineCts?.Cancel();
        _optiFineCts?.Dispose();
        _optiFineCts = null;
        _optiFineVersions = null;
        _optiFineVersionsFor = null;
        _optiFineSpec = null;
        if (OptiFineVersionCombo is not null)
        {
            OptiFineVersionCombo.ItemsSource = null;
            OptiFinePickerPanel.Visibility = Visibility.Collapsed;
        }

        BuildLoaderChips(null);
        RenderCheckingStatus();
        UpdateLoaderState();
        UpdateCreateState();

        try
        {
            var availability = await _services.Meta.GetLoaderAvailabilityAsync(version.Id, cts.Token);
            if (cts.IsCancellationRequested || IsFinished) return;

            _availability = availability;
            var requestedOption = availability.Get(requested);
            _loader = requested == LoaderKind.Vanilla || requestedOption is { IsAvailable: true }
                ? requested
                : LoaderKind.Vanilla;

            BuildLoaderChips(availability);
            RenderLoaderStatus(availability);
            UpdateLoaderState();
            UpdateCreateState();

            if (requested != LoaderKind.Vanilla && _loader == LoaderKind.Vanilla)
            {
                var reason = requestedOption.Reason ?? "нет сборки для этой версии";
                LoaderVersionHint.Text = $"{requested.Display()} недоступен: {reason}. Выбрана Vanilla.";
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            if (IsFinished) return;
            _availability = null;
            _loader = LoaderKind.Vanilla;
            BuildLoaderChips(null);
            RenderAvailabilityError(ex);
            UpdateLoaderState();
        }
        finally
        {
            if (!cts.IsCancellationRequested)
            {
                _availabilityLoading = false;
                UpdateCreateState();
            }
        }
    }

    private void RenderCheckingStatus()
    {
        LoaderStatusList.Children.Clear();
        LoaderStatusList.Children.Add(BuildStatusRow(
            "Загрузчики", "Проверяем Forge, NeoForge, Fabric и OptiFine…",
            (Brush)FindResource("WarningBrush"), TextMuted: true));
    }

    private void RenderAvailabilityError(Exception ex)
    {
        LoaderStatusList.Children.Clear();
        LoaderStatusList.Children.Add(BuildStatusRow(
            "Загрузчики", "Не удалось проверить: " + Fmt.WithoutCodes(ex.Message),
            (Brush)FindResource("WarningBrush"), TextMuted: true));
    }

    private void RenderLoaderStatus(LoaderAvailability availability)
    {
        LoaderStatusList.Children.Clear();
        foreach (var option in availability.Options)
        {
            var color = option.IsAvailable
                ? option.IsPreview ? (Brush)FindResource("WarningBrush") : (Brush)FindResource("SuccessBrush")
                : option.Reason?.StartsWith("Не удалось", StringComparison.Ordinal) == true
                    ? (Brush)FindResource("WarningBrush")
                    : (Brush)FindResource("TextMutedBrush");
            LoaderStatusList.Children.Add(BuildStatusRow(option.Name, option.StatusText, color, !option.IsAvailable));
        }
    }

    private static Grid BuildStatusRow(string name, string status, Brush color, bool TextMuted)
    {
        var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(82) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var dot = new Ellipse
        {
            Width = 6,
            Height = 6,
            Fill = color,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(1, 0, 8, 0)
        };
        row.Children.Add(dot);

        var nameText = new TextBlock
        {
            Text = name,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = (Brush)Application.Current.FindResource(TextMuted ? "TextSecondaryBrush" : "TextPrimaryBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetColumn(nameText, 1);
        row.Children.Add(nameText);

        var statusText = new TextBlock
        {
            Text = status,
            FontSize = 10,
            Foreground = color,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 0, 0)
        };
        Grid.SetColumn(statusText, 2);
        row.Children.Add(statusText);
        return row;
    }

    private void UpdateCreateState()
    {
        if (CreateButton is null) return;
        var option = _loader == LoaderKind.Vanilla ? null : _availability?.Get(_loader);
        var loaderReady = _loader == LoaderKind.Vanilla
                          || (option is { IsAvailable: true }
                              && !string.IsNullOrWhiteSpace(LoaderVersionBox.Text)
                              && (_loader != LoaderKind.ForgeOptiFine || !string.IsNullOrWhiteSpace(_optiFineSpec)));
        var valid = !_busy
                    && !_availabilityLoading
                    && NameBox.Text.Trim().Length >= 2
                    && SelectedVersion is not null
                    && loaderReady;
        CreateButton.IsEnabled = valid;

        FooterHint.Text = _busy
            ? "Создаём сборку…"
            : _availabilityLoading
                ? "Проверяем, какие загрузчики поддерживают эту версию…"
                : _loader == LoaderKind.Vanilla
                    ? "Minecraft скачается при первом запуске."
                    : _loader == LoaderKind.ForgeOptiFine
                        ? $"Выбрано: {_loader.DisplayLoaderVersion(LoaderVersionBox.Text, _optiFineSpec)}."
                        : $"Выбрано: {_loader.DisplayLoaderVersion(LoaderVersionBox.Text)}.";
    }

    private void NameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        UpdateCreateState();
    }

    private void LoaderVersionBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        UpdateCreateState();
    }

    private void GameVersionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;
        UpdateCreateState();
        _ = RefreshLoaderAvailabilityAsync();
    }

    private async void Create_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var name = NameBox.Text.Trim();
        if (name.Length < 2)
        {
            ShowError("Название сборки должно содержать хотя бы 2 символа.");
            return;
        }
        if (SelectedVersion is not { } version)
        {
            ShowError("Выберите версию Minecraft.");
            return;
        }
        if (_availabilityLoading)
        {
            ShowError("Дождитесь окончания проверки загрузчиков.");
            return;
        }
        if (_loader != LoaderKind.Vanilla)
        {
            var option = _availability?.Get(_loader);
            if (option is not { IsAvailable: true })
            {
                ShowError($"{_loader.Display()} недоступен для Minecraft {version.Id}. " +
                          "Выберите Vanilla или другую версию игры.");
                return;
            }
            if (string.IsNullOrWhiteSpace(LoaderVersionBox.Text))
            {
                ShowError($"Укажите версию {_loader.Display()} — без неё сборка не запустится.");
                return;
            }
            if (_loader == LoaderKind.ForgeOptiFine && string.IsNullOrWhiteSpace(_optiFineSpec))
            {
                ShowError("Выберите версию OptiFine для комбинированной сборки.");
                return;
            }
        }

        _busy = true;
        CreateButton.IsEnabled = false;
        CreateButtonText.Text = "Создаём…";
        UpdateCreateState();
        try
        {
            var instance = new GameInstance
            {
                Name = name,
                MinecraftVersion = version.Id,
                Loader = _loader,
                LoaderVersion = _loader == LoaderKind.Vanilla ? null : LoaderVersionBox.Text.Trim(),
                OptiFineVersion = _loader == LoaderKind.ForgeOptiFine ? _optiFineSpec : null,
                IconStyle = _iconStyle,
                Note = _loader switch
                {
                    LoaderKind.Vanilla => "Новая ванильная сборка. Всё готово к приключениям.",
                    LoaderKind.OptiFine => "Сборка с OptiFine: шейдеры, графика и стабильный FPS.",
                    LoaderKind.ForgeOptiFine => "Forge + OptiFine: моды и графика в одной сборке.",
                    LoaderKind.NeoForge => "Сборка NeoForge: современные моды и стабильный запуск.",
                    _ => $"Новая сборка с {_loader.Display()}. Моды можно установить из каталога."
                },
                MemoryMb = (MemoryCombo.SelectedItem as MemoryOption)?.MemoryMb
            };
            await _services.Instances.AddAsync(instance);
            Finish(true);
        }
        catch (Exception ex)
        {
            _busy = false;
            CreateButton.IsEnabled = true;
            CreateButtonText.Text = "Создать сборку";
            ShowError("Не удалось создать сборку: " + Fmt.WithoutCodes(ex.Message));
            UpdateCreateState();
        }
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Finish(false);

    private void Close_Click(object sender, RoutedEventArgs e) => Finish(false);

    private sealed record MemoryOption(string Label, int? MemoryMb);
}
