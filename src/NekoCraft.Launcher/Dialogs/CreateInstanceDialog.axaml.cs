using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using NekoCraft.Launcher.Controls;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Dialogs;

public partial class CreateInstanceDialog : ModalDialog
{
    private sealed record MemoryOption(string Label, int? Value)
    {
        public override string ToString() => Label;
    }

    private sealed record VersionRow(
        string Id,
        string Type,
        string Channel,
        string Icon,
        string DateText,
        IBrush Brush,
        IBrush SoftBrush);

    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");

    private static readonly string[] AllChannels = { "release", "snapshot", "old_beta", "old_alpha" };

    private readonly AppServices _services;
    private readonly List<MemoryOption> _memoryOptions = new();
    private readonly List<VersionRow> _allVersions = new();
    private readonly ObservableCollection<VersionRow> _versionItems = new();
    private readonly ObservableCollection<LoaderVersionInfo> _loaderVersions = new();
    private readonly ObservableCollection<LoaderVersionInfo> _optiFineVersions = new();
    private readonly HashSet<string> _channels = new(StringComparer.OrdinalIgnoreCase) { "release" };
    private readonly Dictionary<LoaderKind, Button> _loaderCards;
    private readonly Dictionary<LoaderKind, TextBlock> _loaderStatus;
    private readonly Button[] _presetButtons;
    private readonly CancellationTokenSource _lifetime = new();

    private VersionManifest? _manifest;
    private VersionRow? _selectedVersion;
    private LoaderAvailability? _availability;
    private LoaderKind _loader = LoaderKind.Vanilla;
    private LoaderVersionInfo? _selectedLoaderVersion;
    private LoaderVersionInfo? _selectedOptiFine;
    private int _coverPreset;
    private string? _uploadedCoverPath;
    private string? _uploadedCoverName;
    private bool _optiFineChecked;
    private bool _creating;
    private bool _ready;
    private bool _initialized;
    private bool _syncingVersionSelection;
    private int _versionRequestId;
    private int _loaderRequestId;
    private int _loaderVersionsRequestId;
    private int _optiFineRequestId;

    public GameInstance? Result { get; private set; }

    public CreateInstanceDialog() : this(App.Services) { }

    public CreateInstanceDialog(AppServices services)
    {
        _services = services;
        InitializeComponent();

        _loaderCards = new Dictionary<LoaderKind, Button>
        {
            [LoaderKind.Vanilla] = VanillaCard,
            [LoaderKind.Fabric] = FabricCard,
            [LoaderKind.Forge] = ForgeCard,
            [LoaderKind.NeoForge] = NeoForgeCard,
            [LoaderKind.Quilt] = QuiltCard,
            [LoaderKind.LiteLoader] = LiteLoaderCard
        };
        _loaderStatus = new Dictionary<LoaderKind, TextBlock>
        {
            [LoaderKind.Vanilla] = VanillaCardStatus,
            [LoaderKind.Fabric] = FabricCardStatus,
            [LoaderKind.Forge] = ForgeCardStatus,
            [LoaderKind.NeoForge] = NeoForgeCardStatus,
            [LoaderKind.Quilt] = QuiltCardStatus,
            [LoaderKind.LiteLoader] = LiteLoaderCardStatus
        };
        _presetButtons = new[] { PresetButton0, PresetButton1, PresetButton2, PresetButton3, PresetButton4, PresetButton5 };

        VersionPopup.PlacementTarget = VersionButton;
        VersionList.ItemsSource = _versionItems;
        LoaderVersionCombo.ItemsSource = _loaderVersions;
        OptiFineCombo.ItemsSource = _optiFineVersions;

        BuildMemoryOptions();
        UpdateChannelChipStyles();
        UpdateCoverPreview();
        UpdateLoaderCards();
        UpdateSummary();
        _initialized = true;
    }

    public static async Task<GameInstance?> ShowAsync(Window owner, AppServices services)
    {
        var dialog = new CreateInstanceDialog(services);
        await ModalDialog.ShowAsync(owner, dialog);
        return dialog.Result;
    }

    protected override void OnShown()
    {
        if (_ready) return;
        _ready = true;
        NameBox.Text = "Новая сборка";
        NameBox.SelectAll();
        UpdateCoverPreview();
        UpdateSummary();
        _ = LoadVersionsAsync();
    }

    protected override void OnClosed()
    {
        VersionPopup.IsOpen = false;
        _lifetime.Cancel();
    }

    private void BuildMemoryOptions()
    {
        _memoryOptions.Clear();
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

    // ─────────────────────────── Версии Minecraft ───────────────────────────

    private static (string Channel, string Icon, IBrush Brush, IBrush Soft) ChannelStyle(string type) => type switch
    {
        "release" => ("Релиз", "rocket", Hex("#4BC97D"), Hex("#1D3327")),
        "snapshot" => ("Снапшот", "camera", Hex("#E8B04A"), Hex("#352C1C")),
        "old_beta" => ("Beta", "bug", Hex("#7FB2FF"), Hex("#1C2838")),
        "old_alpha" => ("Alpha", "clock", Hex("#B995FF"), Hex("#271F39")),
        _ => ("Версия", "layers", Hex("#B4BCC8"), Hex("#262B33"))
    };

    private static VersionRow CreateRow(GameVersionInfo info)
    {
        var style = ChannelStyle(info.Type);
        var date = info.ReleaseTime == default
            ? "дата неизвестна"
            : info.ReleaseTime.ToLocalTime().ToString("d MMM yyyy", Ru);
        return new VersionRow(info.Id, info.Type, style.Channel, style.Icon, date, style.Brush, style.Soft);
    }

    private async Task LoadVersionsAsync()
    {
        var request = ++_versionRequestId;
        HideError();
        RetryVersionsButton.IsVisible = false;
        VersionCountText.Text = "загружаем…";
        VersionStatusText.Text = "Получаем официальный список версий Minecraft…";
        if (_selectedVersion is null)
        {
            VersionSelectedText.Text = "Загружаем версии…";
            VersionSelectedCaption.Text = "Обычно это занимает пару секунд";
        }

        try
        {
            var manifest = await _services.Meta.GetManifestAsync(ct: _lifetime.Token);
            if (request != _versionRequestId) return;

            _manifest = manifest;
            _allVersions.Clear();
            foreach (var version in manifest.Versions)
                _allVersions.Add(CreateRow(version));

            VersionCountText.Text = $"{_allVersions.Count} версий";
            ReleaseCountText.Text = CountChannel("release");
            SnapshotCountText.Text = CountChannel("snapshot");
            BetaCountText.Text = CountChannel("old_beta");
            AlphaCountText.Text = CountChannel("old_alpha");

            var preferred = _selectedVersion is not null
                ? _allVersions.FirstOrDefault(r => string.Equals(r.Id, _selectedVersion.Id, StringComparison.OrdinalIgnoreCase))
                : null;
            preferred ??= _allVersions.FirstOrDefault(r => r.Type == "release" && r.Id == manifest.Latest.Release)
                         ?? _allVersions.FirstOrDefault(r => r.Type == "release")
                         ?? _allVersions.FirstOrDefault();

            RefreshVersionList();

            if (preferred is not null)
            {
                SelectVersion(preferred);
            }
            else
            {
                VersionSelectedText.Text = "Выберите версию";
                VersionSelectedCaption.Text = "Список версий пуст";
                VersionStatusText.Text = "Мойанг не вернул ни одной версии. Попробуйте обновить список.";
                RetryVersionsButton.IsVisible = true;
            }
        }
        catch (OperationCanceledException)
        {
            // Диалог закрыли во время загрузки — ничего не делаем.
        }
        catch (Exception ex)
        {
            if (request != _versionRequestId) return;
            _allVersions.Clear();
            RefreshVersionList();
            VersionCountText.Text = "ошибка загрузки";
            VersionStatusText.Text = "Не удалось получить список версий. Проверьте подключение к интернету и попробуйте ещё раз.";
            RetryVersionsButton.IsVisible = true;
            VersionSelectedText.Text = "Нет списка версий";
            VersionSelectedCaption.Text = "Нажмите «Повторить»";
            ShowError("Не удалось загрузить список версий Minecraft: " + Fmt.WithoutCodes(ex.Message));
        }
    }

    private string CountChannel(string channel)
        => _allVersions.Count(r => string.Equals(r.Type, channel, StringComparison.OrdinalIgnoreCase)).ToString(CultureInfo.InvariantCulture);

    private void RefreshVersionList()
    {
        if (!_initialized) return;
        var query = VersionSearchBox.Text?.Trim() ?? string.Empty;
        _versionItems.Clear();
        foreach (var row in _allVersions)
        {
            if (!_channels.Contains(row.Type)) continue;
            if (query.Length > 0 && row.Id.IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
            _versionItems.Add(row);
        }

        var count = _versionItems.Count;
        VersionPopupCountText.Text = _allVersions.Count == 0 ? string.Empty : $"{count} из {_allVersions.Count}";
        VersionEmptyPanel.IsVisible = count == 0 && _allVersions.Count > 0;
        VersionList.IsVisible = count > 0;
        if (_allVersions.Count > 0)
            VersionCountText.Text = count == _allVersions.Count ? $"{count} версий" : $"показано {count} из {_allVersions.Count}";

        SyncVersionListSelection();
    }

    private void SyncVersionListSelection()
    {
        _syncingVersionSelection = true;
        try
        {
            VersionList.SelectedItem = _selectedVersion is null
                ? null
                : _versionItems.FirstOrDefault(r => string.Equals(r.Id, _selectedVersion.Id, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            _syncingVersionSelection = false;
        }
    }

    private void SelectVersion(VersionRow row)
    {
        var changed = _selectedVersion is null || !string.Equals(_selectedVersion.Id, row.Id, StringComparison.OrdinalIgnoreCase);
        _selectedVersion = row;

        VersionSelectedText.Text = row.Id;
        VersionSelectedCaption.Text = $"{row.Channel} · {row.DateText}";
        VersionBadge.Background = row.SoftBrush;
        VersionBadgeIcon.Glyph = row.Icon;
        VersionBadgeIcon.Foreground = row.Brush;
        VersionStatusText.Text = $"{row.Channel} · {row.DateText}";

        SyncVersionListSelection();

        UpdateSummary();

        if (changed) _ = LoadAvailabilityAsync(row.Id);
    }

    private void ChannelChip_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string channel }) return;
        if (_channels.Contains(channel))
        {
            if (_channels.Count == 1)
            {
                _ = FlashHintAsync("Хотя бы один канал версий должен оставаться включённым.");
                return;
            }
            _channels.Remove(channel);
        }
        else
        {
            _channels.Add(channel);
        }
        UpdateChannelChipStyles();
        RefreshVersionList();
    }

    private async Task FlashHintAsync(string message)
    {
        VersionStatusText.Text = message;
        await Task.Delay(2600);
        if (_selectedVersion is { } row && !_lifetime.IsCancellationRequested)
            VersionStatusText.Text = $"{row.Channel} · {row.DateText}";
    }

    private void UpdateChannelChipStyles()
    {
        SetChipActive(ReleaseChip, "release");
        SetChipActive(SnapshotChip, "snapshot");
        SetChipActive(BetaChip, "old_beta");
        SetChipActive(AlphaChip, "old_alpha");
    }

    private void SetChipActive(Button chip, string channel)
    {
        if (_channels.Contains(channel))
        {
            if (!chip.Classes.Contains("active")) chip.Classes.Add("active");
        }
        else
        {
            chip.Classes.Remove("active");
        }
    }

    private void VersionButton_Click(object? sender, RoutedEventArgs e)
    {
        if (VersionPopup.IsOpen)
        {
            VersionPopup.IsOpen = false;
            return;
        }
        if (_allVersions.Count == 0)
        {
            _ = LoadVersionsAsync();
            return;
        }

        var width = Math.Max(VersionButton.Bounds.Width, 440);
        VersionDropdown.Width = width;
        VersionPopup.IsOpen = true;
        RefreshVersionList();
        if (_selectedVersion is not null && VersionList.SelectedItem is VersionRow current)
        {
            Dispatcher.UIThread.Post(() =>
            {
                try { VersionList.ScrollIntoView(current); } catch { /* список ещё не отрисован */ }
            }, DispatcherPriority.Background);
        }
        Dispatcher.UIThread.Post(() =>
        {
            try { VersionSearchBox.Focus(); } catch { /* попап ещё открывается */ }
        }, DispatcherPriority.Input);
    }

    private void VersionSearchBox_TextChanged(object? sender, TextChangedEventArgs e) => RefreshVersionList();

    private void VersionList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_initialized || _syncingVersionSelection) return;
        if (VersionList.SelectedItem is not VersionRow row) return;
        var same = _selectedVersion is not null &&
                   string.Equals(_selectedVersion.Id, row.Id, StringComparison.OrdinalIgnoreCase);
        if (!same) SelectVersion(row);
        if (VersionPopup.IsOpen) VersionPopup.IsOpen = false;
    }

    private void VersionList_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_initialized) return;
        if (e.InitialPressMouseButton != MouseButton.Left) return;
        if (e.Source is not Control { DataContext: VersionRow row }) return;
        var same = _selectedVersion is not null &&
                   string.Equals(_selectedVersion.Id, row.Id, StringComparison.OrdinalIgnoreCase);
        if (!same) SelectVersion(row);
        if (VersionPopup.IsOpen) VersionPopup.IsOpen = false;
        e.Handled = true;
    }

    private void VersionPopup_Closed(object? sender, EventArgs e)
    {
        // Ничего дополнительного: выбор уже применён в SelectionChanged.
    }

    private void RetryVersions_Click(object? sender, RoutedEventArgs e) => _ = LoadVersionsAsync();

    // ─────────────────────────── Загрузчики ───────────────────────────

    private async Task LoadAvailabilityAsync(string minecraftVersion)
    {
        var request = ++_loaderRequestId;
        _availability = null;
        _loader = LoaderKind.Vanilla;
        _optiFineChecked = false;
        _selectedLoaderVersion = null;
        _selectedOptiFine = null;
        _loaderVersions.Clear();
        _optiFineVersions.Clear();
        OptiFineCheck.IsChecked = false;
        OptiFineRow.IsVisible = false;
        OptiFineAddonPanel.IsVisible = false;
        UpdateLoaderCards();
        UpdateLoaderPanels();
        UpdateSummary();

        LoaderHeaderHint.Text = "проверяем загрузчики…";
        foreach (var pair in _loaderStatus)
        {
            if (pair.Key == LoaderKind.Vanilla)
            {
                pair.Value.Text = "без загрузчика";
                pair.Value.Foreground = ResBrush("TextMutedBrush", "#8B93A1");
            }
            else
            {
                pair.Value.Text = "проверяем…";
                pair.Value.Foreground = ResBrush("TextMutedBrush", "#8B93A1");
            }
        }
        if (_selectedVersion is { } row)
            VersionStatusText.Text = $"{row.Channel} · {row.DateText} · проверяем загрузчики…";

        try
        {
            var availability = await _services.Meta.GetLoaderAvailabilityAsync(minecraftVersion, _lifetime.Token);
            if (request != _loaderRequestId) return;
            _availability = availability;
            ApplyAvailability(availability);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (request != _loaderRequestId) return;
            LoaderHeaderHint.Text = "не удалось проверить загрузчики";
            foreach (var pair in _loaderStatus)
            {
                if (pair.Key == LoaderKind.Vanilla) continue;
                pair.Value.Text = "недоступно";
                pair.Value.Foreground = Hex("#D27A7A");
            }
            UpdateLoaderCards();
            if (_selectedVersion is { } failedRow)
                VersionStatusText.Text = $"{failedRow.Channel} · {failedRow.DateText}";
            ShowError("Не удалось проверить загрузчики: " + Fmt.WithoutCodes(ex.Message));
        }
    }

    private void ApplyAvailability(LoaderAvailability availability)
    {
        var available = 0;
        foreach (var pair in _loaderCards)
        {
            var kind = pair.Key;
            var card = pair.Value;
            var status = _loaderStatus[kind];
            if (kind == LoaderKind.Vanilla)
            {
                card.IsEnabled = true;
                status.Text = "без загрузчика";
                status.Foreground = ResBrush("TextMutedBrush", "#8B93A1");
                ToolTip.SetTip(card, "Чистый Minecraft без модов и загрузчиков");
                continue;
            }

            var option = availability.Get(kind);
            card.IsEnabled = option.IsAvailable;
            status.Text = option.IsAvailable ? ShortVersion(option) : "недоступно";
            status.Foreground = option.IsAvailable
                ? ResBrush("TextSecondaryBrush", "#C3C8D0")
                : Hex("#D27A7A");
            ToolTip.SetTip(card, option.IsAvailable ? option.VersionLabel : option.Reason ?? "Недоступно");
            if (option.IsAvailable) available++;
        }

        LoaderHeaderHint.Text = available > 0
            ? $"доступно загрузчиков: {available} — выберите один"
            : "для этой версии доступен только Vanilla";
        if (_selectedVersion is { } row)
            VersionStatusText.Text = $"{row.Channel} · {row.DateText} · доступно загрузчиков: {available}";

        UpdateLoaderCards();
        UpdateLoaderPanels();
        UpdateForgeAddonState();
        UpdateSummary();
    }

    private static string ShortVersion(LoaderOption option)
    {
        if (!string.IsNullOrWhiteSpace(option.Version)) return option.Version!;
        return option.IsPreview ? "preview" : "доступно";
    }

    private void LoaderCard_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } card) return;
        if (!Enum.TryParse<LoaderKind>(tag, true, out var kind)) return;
        if (kind != LoaderKind.Vanilla)
        {
            var option = _availability?.Get(kind);
            if (option is null || !option.IsAvailable) return;
        }
        if (_loader == kind && (kind == LoaderKind.Vanilla || _loaderVersions.Count > 0)) return;
        SetLoader(kind);
    }

    private void SetLoader(LoaderKind kind)
    {
        _loader = kind;
        if (kind != LoaderKind.Forge)
        {
            _optiFineChecked = false;
            _selectedOptiFine = null;
            OptiFineCheck.IsChecked = false;
            OptiFineRow.IsVisible = false;
            _optiFineVersions.Clear();
        }
        UpdateLoaderCards();
        UpdateLoaderPanels();
        UpdateSummary();
        if (kind != LoaderKind.Vanilla)
            _ = LoadLoaderVersionsAsync(kind);
    }

    private void UpdateLoaderCards()
    {
        foreach (var pair in _loaderCards)
        {
            var selected = pair.Key == _loader;
            var classes = pair.Value.Classes;
            if (selected)
            {
                if (!classes.Contains("selected")) classes.Add("selected");
            }
            else
            {
                classes.Remove("selected");
            }
        }
    }

    private void UpdateLoaderPanels()
    {
        if (_loader == LoaderKind.Vanilla)
        {
            Reveal(LoaderDetailPanel, false);
            VanillaPanel.IsVisible = true;
            OptiFineAddonPanel.IsVisible = false;
            return;
        }

        VanillaPanel.IsVisible = false;
        LoaderDetailTitle.Text = $"Версия {_loader.Display()}";
        Reveal(LoaderDetailPanel, true);
        OptiFineAddonPanel.IsVisible = _loader == LoaderKind.Forge;
    }

    private void UpdateForgeAddonState()
    {
        if (_loader != LoaderKind.Forge) return;
        var optiFine = _availability?.Get(LoaderKind.OptiFine);
        var canUse = optiFine is { IsAvailable: true };
        OptiFineCheck.IsEnabled = canUse;
        if (!canUse)
        {
            OptiFineCheck.IsChecked = false;
            _optiFineChecked = false;
            _selectedOptiFine = null;
            _optiFineVersions.Clear();
            OptiFineRow.IsVisible = false;
        }
        OptiFineHintText.Text = canUse
            ? "OptiFine добавит шейдеры, динамическое освещение и оптимизацию."
            : $"OptiFine для этой версии недоступен: {optiFine?.Reason ?? "нет подходящей сборки"}.";
    }

    private async Task LoadLoaderVersionsAsync(LoaderKind kind)
    {
        var minecraftVersion = _selectedVersion?.Id;
        if (minecraftVersion is null || kind == LoaderKind.Vanilla) return;

        var request = ++_loaderVersionsRequestId;
        _loaderVersions.Clear();
        _selectedLoaderVersion = null;
        LoaderVersionCombo.IsEnabled = false;
        LoaderVersionCombo.SelectedItem = null;
        ReloadLoaderButton.IsEnabled = false;
        SetLoaderState("загружаем…", ok: true, loading: true);
        LoaderDetailCaption.Text = "Получаем список версий загрузчика…";
        UpdateSummary();

        try
        {
            var versions = await _services.Meta.GetLoaderVersionsAsync(kind, minecraftVersion, _lifetime.Token);
            if (request != _loaderVersionsRequestId || _loader != kind) return;

            foreach (var version in versions) _loaderVersions.Add(version);
            var choice = _loaderVersions.FirstOrDefault(v => v.IsRecommended) ?? _loaderVersions.FirstOrDefault();
            if (choice is not null)
            {
                LoaderVersionCombo.SelectedItem = choice;
                _selectedLoaderVersion = choice;
                LoaderVersionCombo.IsEnabled = true;
                SetLoaderState(choice.IsRecommended ? "рекомендуемая" : "готова", ok: true, loading: false);
                LoaderDetailCaption.Text = BuildLoaderCaption(kind, choice);
                ReloadLoaderButton.IsEnabled = true;
            }
            else
            {
                SetLoaderState("нет версий", ok: false, loading: false);
                LoaderDetailCaption.Text = $"Для {kind.Display()} не нашлось подходящих версий под Minecraft {minecraftVersion}. Выберите другой загрузчик или версию игры.";
                ReloadLoaderButton.IsEnabled = true;
            }
            UpdateSummary();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (request != _loaderVersionsRequestId || _loader != kind) return;
            SetLoaderState("ошибка", ok: false, loading: false);
            LoaderDetailCaption.Text = "Не удалось получить список версий: " + Fmt.WithoutCodes(ex.Message) + ". Попробуйте обновить список.";
            ReloadLoaderButton.IsEnabled = true;
            UpdateSummary();
        }
    }

    private string BuildLoaderCaption(LoaderKind kind, LoaderVersionInfo selected)
    {
        var description = kind switch
        {
            LoaderKind.Fabric => "Лёгкий загрузчик модов и оптимизаций. Версия установится при первом запуске.",
            LoaderKind.Quilt => "Современный лёгкий загрузчик, совместимый с большинством модов Fabric.",
            LoaderKind.Forge => "Классический загрузчик модов и модпаков. Установится автоматически при первом запуске.",
            LoaderKind.NeoForge => "Современное продолжение Forge для новых версий Minecraft.",
            LoaderKind.LiteLoader => "Лёгкие клиентские моды через tweak-класс. Установится при первом запуске.",
            LoaderKind.OptiFine => "Шейдеры, динамическое освещение и оптимизация графики.",
            _ => "Версия загрузчика."
        };
        var note = string.IsNullOrWhiteSpace(selected.Note) ? string.Empty : $" ({selected.Note})";
        var badge = selected.IsRecommended
            ? " Отмечена как рекомендуемая."
            : selected.ShowLatestBadge ? " Самая свежая версия." : string.Empty;
        return description + note + badge;
    }

    private void SetLoaderState(string text, bool ok, bool loading)
    {
        LoaderStateText.Text = text;
        LoaderStatePill.Classes.Remove("accent");
        LoaderStatePill.Classes.Remove("amber");
        LoaderStatePill.Classes.Remove("danger");
        LoaderStatePill.Classes.Remove("success");
        if (ok) LoaderStatePill.Classes.Add("accent");
        else if (loading) LoaderStatePill.Classes.Add("amber");
        else LoaderStatePill.Classes.Add("danger");
    }

    private void LoaderVersionCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_initialized) return;
        _selectedLoaderVersion = LoaderVersionCombo.SelectedItem as LoaderVersionInfo;
        if (_selectedLoaderVersion is not null && _loader != LoaderKind.Vanilla && !_optiFineChecked)
        {
            SetLoaderState(_selectedLoaderVersion.IsRecommended ? "рекомендуемая" : "готова", ok: true, loading: false);
            LoaderDetailCaption.Text = BuildLoaderCaption(_loader, _selectedLoaderVersion);
        }
        UpdateSummary();
    }

    private void ReloadLoader_Click(object? sender, RoutedEventArgs e)
    {
        if (_loader == LoaderKind.Vanilla) return;
        if (_availability?.Get(_loader) is { IsAvailable: false })
        {
            _ = LoadAvailabilityAsync(_selectedVersion?.Id ?? string.Empty);
            return;
        }
        _ = LoadLoaderVersionsAsync(_loader);
    }

    // ─────────────────────────── OptiFine поверх Forge ───────────────────────────

    private void OptiFineCheck_Click(object? sender, RoutedEventArgs e)
    {
        if (_loader != LoaderKind.Forge) return;
        _optiFineChecked = OptiFineCheck.IsChecked == true;
        if (!_optiFineChecked)
        {
            _selectedOptiFine = null;
            _optiFineVersions.Clear();
            OptiFineRow.IsVisible = false;
            if (_selectedLoaderVersion is not null)
            {
                LoaderDetailTitle.Text = "Версия Forge";
                LoaderDetailCaption.Text = BuildLoaderCaption(LoaderKind.Forge, _selectedLoaderVersion);
                SetLoaderState(_selectedLoaderVersion.IsRecommended ? "рекомендуемая" : "готова", ok: true, loading: false);
            }
            UpdateSummary();
            return;
        }

        LoaderDetailTitle.Text = "Версия Forge + OptiFine";
        Reveal(OptiFineRow, true);
        _ = LoadOptiFineVersionsAsync();
    }

    private async Task LoadOptiFineVersionsAsync()
    {
        var minecraftVersion = _selectedVersion?.Id;
        if (minecraftVersion is null) return;

        var request = ++_optiFineRequestId;
        _optiFineVersions.Clear();
        _selectedOptiFine = null;
        OptiFineCombo.IsEnabled = false;
        OptiFineCombo.SelectedItem = null;
        OptiFineHintText.Text = "Загружаем версии OptiFine…";
        UpdateSummary();

        try
        {
            var versions = await _services.Meta.GetLoaderVersionsAsync(LoaderKind.OptiFine, minecraftVersion, _lifetime.Token);
            if (request != _optiFineRequestId || !_optiFineChecked) return;
            foreach (var version in versions) _optiFineVersions.Add(version);
            var choice = _optiFineVersions.FirstOrDefault(v => v.IsRecommended) ?? _optiFineVersions.FirstOrDefault();
            if (choice is not null)
            {
                OptiFineCombo.SelectedItem = choice;
                _selectedOptiFine = choice;
                OptiFineCombo.IsEnabled = true;
                OptiFineHintText.Text = "OptiFine добавит шейдеры, динамическое освещение и оптимизацию.";
                SetLoaderState("Forge + OptiFine", ok: true, loading: false);
                LoaderDetailCaption.Text = "Forge и OptiFine будут установлены вместе при первом запуске сборки.";
            }
            else
            {
                OptiFineHintText.Text = "Для этой версии Minecraft нет подходящих сборок OptiFine.";
                LoaderDetailCaption.Text = "Снимите галочку OptiFine, чтобы создать сборку только с Forge.";
                SetLoaderState("нет OptiFine", ok: false, loading: false);
            }
            UpdateSummary();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            if (request != _optiFineRequestId || !_optiFineChecked) return;
            OptiFineHintText.Text = "Не удалось получить список OptiFine: " + Fmt.WithoutCodes(ex.Message);
            LoaderDetailCaption.Text = "Снимите галочку OptiFine или попробуйте ещё раз.";
            SetLoaderState("ошибка", ok: false, loading: false);
            UpdateSummary();
        }
    }

    private void OptiFineCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_initialized) return;
        _selectedOptiFine = OptiFineCombo.SelectedItem as LoaderVersionInfo;
        UpdateSummary();
    }

    // ─────────────────────────── Обложка и название ───────────────────────────

    private void CoverPreset_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } || !int.TryParse(tag, out var index)) return;
        _coverPreset = Math.Clamp(index, 0, 5);
        _uploadedCoverPath = null;
        _uploadedCoverName = null;
        UpdateCoverPreview();
    }

    private async void PickCover_Click(object? sender, RoutedEventArgs e)
    {
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null) return;
        try
        {
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Выберите обложку для сборки",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("Изображения")
                    {
                        Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp", "*.gif" },
                        MimeTypes = new[] { "image/png", "image/jpeg", "image/webp", "image/bmp", "image/gif" },
                        AppleUniformTypeIdentifiers = new[] { "public.image" }
                    }
                }
            });
            var path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
            if (string.IsNullOrWhiteSpace(path)) return;

            try
            {
                using var probe = new Bitmap(path);
                if (probe.PixelSize.Width < 16 || probe.PixelSize.Height < 16)
                {
                    ShowError("Картинка слишком маленькая — выберите изображение хотя бы 16×16 пикселей.");
                    return;
                }
            }
            catch
            {
                ShowError("Не удалось открыть картинку. Подойдут PNG, JPG, WEBP, BMP или GIF.");
                return;
            }

            _uploadedCoverPath = path;
            _uploadedCoverName = Path.GetFileName(path);
            HideError();
            UpdateCoverPreview();
        }
        catch (Exception ex)
        {
            ShowError("Не удалось выбрать файл: " + Fmt.WithoutCodes(ex.Message));
        }
    }

    private void RemoveCover_Click(object? sender, RoutedEventArgs e)
    {
        _uploadedCoverPath = null;
        _uploadedCoverName = null;
        UpdateCoverPreview();
    }

    private void UpdateCoverPreview()
    {
        if (!_initialized && CoverPreview is null) return;
        var hasUpload = !string.IsNullOrWhiteSpace(_uploadedCoverPath);
        CoverPreview.CoverPreset = _coverPreset;
        CoverPreview.CoverPath = hasUpload ? _uploadedCoverPath : null;
        CoverPreview.GameRoot = null;
        CoverPreview.Initials = ComputeInitials(NameBox?.Text);

        UploadedRow.IsVisible = hasUpload;
        UploadedNameText.Text = hasUpload
            ? _uploadedCoverName ?? Path.GetFileName(_uploadedCoverPath)
            : string.Empty;
        ToolTip.SetTip(UploadedNameText, hasUpload ? _uploadedCoverPath : null);

        for (var i = 0; i < _presetButtons.Length; i++)
        {
            var button = _presetButtons[i];
            var active = !hasUpload && i == _coverPreset;
            if (active)
            {
                if (!button.Classes.Contains("selected")) button.Classes.Add("selected");
            }
            else
            {
                button.Classes.Remove("selected");
            }
        }
    }

    private static string ComputeInitials(string? name)
    {
        var text = (name ?? string.Empty).Trim();
        if (text.Length == 0) return "?";
        var words = text.Split(new[] { ' ', '\t', '-', '_' }, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length >= 2)
            return string.Concat(char.ToUpperInvariant(words[0][0]), char.ToUpperInvariant(words[1][0]));
        return text.Length >= 2 ? text[..2].ToUpperInvariant() : text.ToUpperInvariant();
    }

    private void NameBox_TextChanged(object? sender, TextChangedEventArgs e)
    {
        if (!_initialized) return;
        CoverPreview.Initials = ComputeInitials(NameBox.Text);
        UpdateSummary();
        if (ErrorBox.IsVisible) HideError();
    }

    private void MemoryCombo_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_initialized) return;
        UpdateSummary();
    }

    // ─────────────────────────── Сводка, ошибки, создание ───────────────────────────

    private LoaderKind EffectiveKind
        => _loader == LoaderKind.Forge && _optiFineChecked && _selectedOptiFine is not null
            ? LoaderKind.ForgeOptiFine
            : _loader;

    private void UpdateSummary()
    {
        if (SummaryText is null) return;
        if (_selectedVersion is null)
        {
            SummaryText.Text = "Выберите версию Minecraft";
            return;
        }

        var kind = EffectiveKind;
        var memory = MemoryCombo?.SelectedItem as MemoryOption;
        var memoryText = memory?.Value is { } mb
            ? string.Create(CultureInfo.InvariantCulture, $"{mb / 1024.0:0.#} ГБ RAM")
            : "память как в лаунчере";

        if (kind == LoaderKind.Vanilla)
        {
            SummaryText.Text = $"{_selectedVersion.Id} · Vanilla · {memoryText}";
            return;
        }

        if (kind == LoaderKind.ForgeOptiFine)
        {
            var optiName = _selectedOptiFine?.Note ?? _selectedOptiFine?.Version ?? "OptiFine";
            SummaryText.Text = $"{_selectedVersion.Id} · Forge + {optiName} · {memoryText}";
            return;
        }

        var version = _selectedLoaderVersion?.Version;
        var loaderText = string.IsNullOrWhiteSpace(version)
            ? $"{kind.Display()} · выберите версию"
            : $"{kind.Display()} {version}";
        SummaryText.Text = $"{_selectedVersion.Id} · {loaderText} · {memoryText}";
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorBox.IsVisible = true;
    }

    private void HideError() => ErrorBox.IsVisible = false;

    private void SetCreating(bool creating)
    {
        _creating = creating;
        CreateButton.IsEnabled = !creating;
        CancelButton.IsEnabled = !creating;
        CreateButtonText.Text = creating ? "Создаём…" : "Создать сборку";
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e)
    {
        if (_creating) return;
        Close();
    }

    private async void Create_Click(object? sender, RoutedEventArgs e)
    {
        if (_creating) return;
        HideError();

        var name = NameBox.Text?.Trim() ?? string.Empty;
        if (name.Length < 2)
        {
            ShowError("Придумайте название сборки — минимум 2 символа.");
            NameBox.Focus();
            return;
        }

        var version = _selectedVersion;
        if (version is null)
        {
            ShowError("Выберите версию Minecraft из списка.");
            return;
        }

        var availability = _availability;
        if (availability is null)
        {
            ShowError("Список загрузчиков ещё загружается — подождите секунду и попробуйте снова.");
            return;
        }

        var kind = EffectiveKind;
        string? loaderVersion = null;
        string? optiFineSpec = null;

        if (kind != LoaderKind.Vanilla)
        {
            var option = availability.Get(kind);
            if (!option.IsAvailable)
            {
                ShowError($"{kind.Display()} недоступен для Minecraft {version.Id}: {option.Reason ?? "нет подходящей версии"}.");
                return;
            }

            if (kind == LoaderKind.ForgeOptiFine)
            {
                if (_selectedOptiFine is null)
                {
                    ShowError("Выберите версию OptiFine или снимите галочку «Добавить OptiFine».");
                    return;
                }
                loaderVersion = _selectedLoaderVersion?.Version ?? availability.Get(LoaderKind.Forge).Version ?? option.Version;
                optiFineSpec = _selectedOptiFine.Version;
                if (string.IsNullOrWhiteSpace(loaderVersion) || string.IsNullOrWhiteSpace(optiFineSpec))
                {
                    ShowError("Не удалось определить версию Forge или OptiFine — обновите список версий.");
                    return;
                }
            }
            else
            {
                loaderVersion = _selectedLoaderVersion?.Version ?? option.Version;
                if (string.IsNullOrWhiteSpace(loaderVersion))
                {
                    ShowError($"Выберите версию загрузчика {kind.Display()} или подождите загрузки списка.");
                    return;
                }
            }
        }

        var instance = new GameInstance
        {
            Name = name,
            MinecraftVersion = version.Id,
            Loader = kind,
            LoaderVersion = loaderVersion,
            OptiFineVersion = optiFineSpec,
            IconStyle = kind switch
            {
                LoaderKind.OptiFine => 1,
                LoaderKind.Forge or LoaderKind.ForgeOptiFine => 2,
                LoaderKind.NeoForge => 3,
                LoaderKind.Fabric or LoaderKind.Quilt => 4,
                _ => 0
            },
            Note = BuildNote(kind),
            MemoryMb = (MemoryCombo.SelectedItem as MemoryOption)?.Value,
            CoverPreset = string.IsNullOrWhiteSpace(_uploadedCoverPath) ? _coverPreset : 0,
            CoverPath = null
        };

        SetCreating(true);
        try
        {
            await _services.Instances.AddAsync(instance);
            Result = instance;

            if (!string.IsNullOrWhiteSpace(_uploadedCoverPath))
            {
                try
                {
                    var directory = instance.GameRoot;
                    Directory.CreateDirectory(directory);
                    var extension = Path.GetExtension(_uploadedCoverPath);
                    if (string.IsNullOrWhiteSpace(extension)) extension = ".png";
                    var fileName = "cover" + extension.ToLowerInvariant();
                    File.Copy(_uploadedCoverPath, Path.Combine(directory, fileName), overwrite: true);
                    instance.CoverPath = fileName;
                    instance.CoverPreset = 0;
                    await _services.Instances.UpdateAsync(instance);
                }
                catch (Exception coverEx)
                {
                    _services.Ui.ShowToast("Сборка создана, но обложку сохранить не удалось",
                        Fmt.WithoutCodes(coverEx.Message), ToastKind.Warning);
                }
            }

            _services.Ui.ShowToast("Сборка создана", $"{instance.Name} · {instance.FullVersionText}", ToastKind.Success);
            Close();
        }
        catch (Exception ex)
        {
            Result = null;
            ShowError("Не удалось создать сборку: " + Fmt.WithoutCodes(ex.Message));
        }
        finally
        {
            if (ErrorBox.IsVisible) SetCreating(false);
            else SetCreating(false);
        }
    }

    private string BuildNote(LoaderKind kind) => kind switch
    {
        LoaderKind.Forge => "Forge-сборка для модов и модпаков.",
        LoaderKind.NeoForge => "NeoForge-сборка для современных модов.",
        LoaderKind.Fabric => "Лёгкая Fabric-сборка для модов и оптимизации.",
        LoaderKind.Quilt => "Quilt-сборка: лёгкий современный загрузчик, совместимый с модами Fabric.",
        LoaderKind.LiteLoader => "LiteLoader: лёгкие клиентские моды для классических версий Minecraft.",
        LoaderKind.OptiFine => "OptiFine: шейдеры и графика.",
        LoaderKind.ForgeOptiFine => "Forge вместе с OptiFine: моды и шейдеры в одной сборке.",
        _ => "Чистая ванильная сборка."
    };

    // ─────────────────────────── Вспомогательные штуки ───────────────────────────

    private void Reveal(Control control, bool show)
    {
        if (show)
        {
            control.IsVisible = true;
            control.Opacity = 0;
            Dispatcher.UIThread.Post(() =>
            {
                if (control.IsVisible) control.Opacity = 1;
            }, DispatcherPriority.Render);
        }
        else if (control.IsVisible)
        {
            control.Opacity = 0;
            _ = HideAfterTransitionAsync(control);
        }
    }

    private static async Task HideAfterTransitionAsync(Control control)
    {
        await Task.Delay(220);
        if (control.Opacity < 0.05) control.IsVisible = false;
    }

    private static IBrush Hex(string hex) => new SolidColorBrush(Color.Parse(hex));

    private static IBrush ResBrush(string key, string fallback)
    {
        if (Application.Current is { } app && app.TryFindResource(key, out var value) && value is IBrush brush)
            return brush;
        return Hex(fallback);
    }
}
