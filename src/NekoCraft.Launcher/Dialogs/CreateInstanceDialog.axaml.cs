using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using NekoCraft.Launcher.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Dialogs;

public partial class CreateInstanceDialog : DialogWindow
{
    private sealed record MemoryOption(string Label, int? Value)
    {
        public override string ToString() => Label;
    }

    private readonly AppServices _services;
    private readonly List<MemoryOption> _memoryOptions = new();
    private readonly List<Button> _loaderChips = new();
    private List<OptiFineVersion> _optiFineVersions = new();
    private LoaderAvailability? _availability;
    private LoaderKind _loader = LoaderKind.Vanilla;
    private CancellationTokenSource? _loadCts;
    private int _loadId;
    private bool _ready;
    private bool _optiFineRequested;
    private bool _creating;

    public CreateInstanceDialog() : this(App.Services) { }

    public CreateInstanceDialog(AppServices services)
    {
        _services = services;
        InitializeComponent();
        BuildMemoryOptions();
        MemoryCombo.SelectedIndex = 0;
    }

    public static async Task<GameInstance?> ShowAsync(Window owner, AppServices services)
    {
        var dialog = new CreateInstanceDialog(services);
        await dialog.ShowDialog(owner);
        return dialog.Result;
    }

    public GameInstance? Result { get; private set; }

    private void BuildMemoryOptions()
    {
        _memoryOptions.Add(new MemoryOption("Как в лаунчере", null));
        foreach (var gb in new[] { 2, 3, 4, 6, 8, 12, 16 })
        {
            var mb = gb * 1024;
            if (mb <= Math.Max(HardwareInfo.MaxMemoryMb, 2048))
                _memoryOptions.Add(new MemoryOption($"{gb} ГБ", mb));
        }
        MemoryCombo.ItemsSource = _memoryOptions;
        MemoryCombo.SelectedIndex = 0;
    }

    private async void Window_Opened(object? sender, EventArgs e)
    {
        _ready = true;
        NameBox.Text = "Новая сборка";
        NameBox.SelectAll();
        await LoadVersionsAsync();
    }

    private async Task LoadVersionsAsync()
    {
        VersionStatus.IsVisible = true;
        VersionStatus.Text = "Загружаем список версий…";
        IReadOnlyList<GameVersionInfo> releases;
        try
        {
            releases = await _services.Meta.GetReleasesAsync();
        }
        catch (Exception ex)
        {
            VersionStatus.Text = "Не удалось получить список версий (" + ex.Message + "). Показаны базовые версии.";
            releases = new[]
            {
                new GameVersionInfo("1.21.4", "release", "", DateTime.UtcNow),
                new GameVersionInfo("1.21.1", "release", "", DateTime.UtcNow),
                new GameVersionInfo("1.20.1", "release", "", DateTime.UtcNow),
                new GameVersionInfo("1.19.2", "release", "", DateTime.UtcNow)
            };
        }
        if (releases.Count == 0) return;
        VersionCombo.ItemsSource = releases;
        var preferred = releases.FirstOrDefault(v => v.Id == "1.21.4") ?? releases[0];
        VersionCombo.SelectedItem = preferred;
        VersionStatus.IsVisible = false;
    }

    private async void Version_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        if (VersionCombo.SelectedItem is not GameVersionInfo version) return;
        await LoadLoadersAsync(version.Id);
    }

    private async Task LoadLoadersAsync(string versionId)
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;
        var id = ++_loadId;
        _availability = null;
        _loader = LoaderKind.Vanilla;
        _optiFineVersions = new();
        _optiFineRequested = false;
        LoaderPanel.IsVisible = true;
        LoaderStatusPanel.Children.Clear();
        var loading = new TextBlock { Text = "Проверяем доступные загрузчики…", Classes = { "caption" } };
        LoaderStatusPanel.Children.Add(loading);
        LoaderVersionRow.IsVisible = false;
        OptiFineRow.IsVisible = false;
        try
        {
            var availability = await _services.Meta.GetLoaderAvailabilityAsync(versionId, ct);
            if (id != _loadId || ct.IsCancellationRequested) return;
            _availability = availability;
            BuildLoaderChips(availability);
            UpdateLoaderUi();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (id != _loadId) return;
            loading.Text = "Не удалось проверить загрузчики: " + ex.Message + ". Доступна только Vanilla.";
            BuildLoaderChips(new LoaderAvailability(versionId, new[]
            {
                new LoaderOption(LoaderKind.Vanilla, "Vanilla", true, null, "Без загрузчика", null)
            }));
            UpdateLoaderUi();
        }
    }

    private void BuildLoaderChips(LoaderAvailability availability)
    {
        LoaderPanel.Children.Clear();
        _loaderChips.Clear();
        var options = availability.Options.Where(o => o.IsAvailable).ToList();
        if (options.All(o => o.Kind != LoaderKind.Vanilla))
            options.Insert(0, new LoaderOption(LoaderKind.Vanilla, "Vanilla", true, null, "Без загрузчика", null));
        if (!options.Any(o => o.Kind == _loader)) _loader = LoaderKind.Vanilla;
        foreach (var option in options)
        {
            var kind = option.Kind;
            var button = new Button
            {
                Content = kind == LoaderKind.Vanilla ? "Без загрузчика" : option.Name,
                Tag = kind
            };
            button.Classes.Add("chip");
            button.Click += (_, _) =>
            {
                _loader = kind;
                UpdateLoaderUi();
                if (kind == LoaderKind.ForgeOptiFine) _ = EnsureOptiFineAsync();
            };
            _loaderChips.Add(button);
            LoaderPanel.Children.Add(button);
        }
        if (_loaderChips.Count == 0)
        {
            var fallback = new Button { Content = "Без загрузчика", Tag = LoaderKind.Vanilla };
            fallback.Classes.Add("chip");
            fallback.Classes.Add("active");
            fallback.Click += (_, _) => { _loader = LoaderKind.Vanilla; UpdateLoaderUi(); };
            _loaderChips.Add(fallback);
            LoaderPanel.Children.Add(fallback);
        }
    }

    private void UpdateLoaderUi()
    {
        foreach (var chip in _loaderChips)
            chip.Classes.Set("active", chip.Tag is LoaderKind k && k == _loader);

        LoaderStatusPanel.Children.Clear();
        if (_availability is null) return;
        foreach (var loaderOption in _availability.Options)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };
            row.Children.Add(new Border
            {
                Width = 6,
                Height = 6,
                CornerRadius = new CornerRadius(3),
                VerticalAlignment = VerticalAlignment.Center,
                Background = loaderOption.IsAvailable
                    ? (IBrush?)Application.Current?.FindResource("SuccessBrush") ?? Brushes.LimeGreen
                    : (IBrush?)Application.Current?.FindResource("TextMutedBrush") ?? Brushes.Gray
            });
            row.Children.Add(new TextBlock
            {
                Text = $"{loaderOption.Name} — {loaderOption.StatusText}",
                FontSize = 11.5,
                Foreground = Application.Current?.FindResource(loaderOption.IsAvailable ? "TextSecondaryBrush" : "TextMutedBrush") as IBrush ?? Brushes.Gray,
                TextWrapping = TextWrapping.Wrap
            });
            LoaderStatusPanel.Children.Add(row);
        }

        var option = _availability.Get(_loader);
        var needsVersion = _loader is LoaderKind.Forge or LoaderKind.ForgeOptiFine;
        LoaderVersionRow.IsVisible = _loader != LoaderKind.Vanilla && _loader != LoaderKind.OptiFine;
        LoaderVersionLabel.Text = _loader switch
        {
            LoaderKind.Forge or LoaderKind.ForgeOptiFine => "Версия Forge (можно изменить вручную)",
            LoaderKind.Fabric => "Версия Fabric (стабильная, изменить нельзя)",
            LoaderKind.NeoForge => "Версия NeoForge",
            _ => "Версия загрузчика"
        };
        LoaderVersionBox.IsReadOnly = !needsVersion;
        var versionText = _loader == LoaderKind.NeoForge && string.IsNullOrWhiteSpace(option.Version)
            ? "подберётся установщиком при запуске"
            : option.Version ?? string.Empty;
        if (!LoaderVersionBox.IsFocused || !needsVersion)
            LoaderVersionBox.Text = versionText;

        OptiFineRow.IsVisible = _loader == LoaderKind.ForgeOptiFine;
    }

    private async Task EnsureOptiFineAsync()
    {
        if (_optiFineRequested) return;
        _optiFineRequested = true;
        var versionId = (VersionCombo.SelectedItem as GameVersionInfo)?.Id;
        if (string.IsNullOrWhiteSpace(versionId)) return;
        var id = _loadId;
        try
        {
            var list = await _services.Meta.GetOptiFineVersionsAsync(versionId);
            if (id != _loadId || _loader != LoaderKind.ForgeOptiFine) return;
            _optiFineVersions = list.ToList();
            if (_optiFineVersions.Count == 0)
            {
                OptiFineCombo.ItemsSource = new[] { "Для этой версии OptiFine не найден" };
                OptiFineCombo.SelectedIndex = 0;
                OptiFineCombo.IsEnabled = false;
                return;
            }
            OptiFineCombo.IsEnabled = true;
            OptiFineCombo.ItemsSource = _optiFineVersions.Select(o => o.DisplayName).ToList();
            var expected = _availability?.Get(LoaderKind.OptiFine).Version;
            var index = _optiFineVersions.FindIndex(o => string.Equals(o.Spec, expected, StringComparison.OrdinalIgnoreCase));
            OptiFineCombo.SelectedIndex = index >= 0 ? index : 0;
        }
        catch (Exception ex)
        {
            if (id != _loadId) return;
            OptiFineCombo.ItemsSource = new[] { "Не удалось загрузить список: " + ex.Message };
            OptiFineCombo.SelectedIndex = 0;
            OptiFineCombo.IsEnabled = false;
        }
    }

    private async void Create_Click(object? sender, RoutedEventArgs e)
    {
        if (_creating) return;
        ErrorBox.IsVisible = false;

        var name = NameBox.Text?.Trim() ?? string.Empty;
        if (name.Length < 2) { ShowError("Введите название сборки (минимум 2 символа)."); NameBox.Focus(); return; }
        if (VersionCombo.SelectedItem is not GameVersionInfo version) { ShowError("Выберите версию Minecraft."); return; }
        if (_availability is null) { ShowError("Список загрузчиков ещё загружается. Подождите пару секунд."); return; }

        var option = _availability.Get(_loader);
        if (!option.IsAvailable)
        {
            ShowError($"{_loader.Display()} недоступен для Minecraft {version.Id}: {option.Reason ?? option.StatusText}");
            return;
        }

        string? loaderVersion = null;
        string? optiFineSpec = null;
        switch (_loader)
        {
            case LoaderKind.Vanilla:
                break;
            case LoaderKind.Forge:
            case LoaderKind.ForgeOptiFine:
                loaderVersion = LoaderVersionBox.Text?.Trim();
                if (string.IsNullOrWhiteSpace(loaderVersion))
                {
                    ShowError("Укажите версию Forge.");
                    LoaderVersionBox.Focus();
                    return;
                }
                break;
            case LoaderKind.Fabric:
                loaderVersion = option.Version;
                if (string.IsNullOrWhiteSpace(loaderVersion)) { ShowError("Не удалось определить версию Fabric."); return; }
                break;
            case LoaderKind.NeoForge:
                loaderVersion = option.Version;
                break;
            case LoaderKind.OptiFine:
                optiFineSpec = option.Version;
                if (string.IsNullOrWhiteSpace(optiFineSpec)) { ShowError("Не удалось определить версию OptiFine."); return; }
                break;
        }

        if (_loader == LoaderKind.ForgeOptiFine)
        {
            var idx = OptiFineCombo.SelectedIndex;
            if (idx < 0 || idx >= _optiFineVersions.Count)
            {
                ShowError("Выберите версию OptiFine или используйте отдельный загрузчик Forge.");
                return;
            }
            optiFineSpec = _optiFineVersions[idx].Spec;
        }

        var memory = (MemoryCombo.SelectedItem as MemoryOption)?.Value;
        var note = _loader switch
        {
            LoaderKind.Forge => "Forge-сборка для модов и модпаков.",
            LoaderKind.NeoForge => "NeoForge-сборка для современных модов.",
            LoaderKind.Fabric => "Лёгкая Fabric-сборка для модов и оптимизации.",
            LoaderKind.OptiFine => "OptiFine: шейдеры и графика. Моды требуют Forge или Fabric.",
            LoaderKind.ForgeOptiFine => "Forge вместе с OptiFine: моды и шейдеры в одной сборке.",
            _ => "Чистая ванильная сборка."
        };
        var iconStyle = _loader switch
        {
            LoaderKind.Fabric => 4,
            LoaderKind.Forge or LoaderKind.ForgeOptiFine => 2,
            LoaderKind.NeoForge => 3,
            LoaderKind.OptiFine => 1,
            _ => 0
        };

        _creating = true;
        CreateButton.IsEnabled = false;
        CreateButton.Content = "Создаём…";
        try
        {
            var instance = new GameInstance
            {
                Name = name,
                MinecraftVersion = version.Id,
                Loader = _loader,
                LoaderVersion = _loader == LoaderKind.Vanilla ? null : loaderVersion,
                OptiFineVersion = _loader == LoaderKind.OptiFine ? optiFineSpec : _loader == LoaderKind.ForgeOptiFine ? optiFineSpec : null,
                IconStyle = iconStyle,
                Note = note,
                MemoryMb = memory
            };
            await _services.Instances.AddAsync(instance);
            Result = instance;
            _services.Ui.ShowToast("Сборка создана", $"{instance.Name} · {instance.FullVersionText}", ToastKind.Success);
            Close();
        }
        catch (Exception ex)
        {
            ShowError("Не удалось создать сборку: " + ex.Message);
        }
        finally
        {
            _creating = false;
            CreateButton.IsEnabled = true;
            CreateButton.Content = "Создать сборку";
        }
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorBox.IsVisible = true;
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();
}
