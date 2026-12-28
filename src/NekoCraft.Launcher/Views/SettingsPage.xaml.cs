using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using NekoCraft.Launcher.Controls;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;
using NekoCraft.Launcher.Theme;

namespace NekoCraft.Launcher.Views;

public partial class SettingsPage : UserControl, IPage
{
    private sealed record JavaOpt(string Label, string? Path)
    {
        public override string ToString() => Label;
    }

    private readonly AppServices _services;
    private readonly List<JavaOpt> _javaOptions = new();
    private readonly Button[] _swatches;
    private readonly Button[] _tabs;
    private readonly Button[] _ramPresets;
    private readonly (string Key, Control Section)[] _sections;
    private string _accent = AccentNames.Mint;
    private bool _ready;
    private bool _presetChanging;
    private UpdateInfo? _update;
    private bool _updating;

    public SettingsPage() : this(App.Services) { }

    public SettingsPage(AppServices services)
    {
        _services = services;
        InitializeComponent();
        _swatches = new[] { SwatchMint, SwatchViolet, SwatchCoral, SwatchAqua, SwatchAmber, SwatchSky };
        _ramPresets = new[] { RamPreset2, RamPreset4, RamPreset8 };
        _sections = new[]
        {
            ("game", (Control)SectionGame),
            ("look", (Control)SectionLook),
            ("integrations", (Control)SectionIntegrations),
            ("about", (Control)SectionAbout)
        };
        _tabs = this.GetLogicalDescendants().OfType<Button>()
            .Where(b => b.Tag is string tag && _sections.Any(sec => sec.Key == tag)).ToArray();
        ShowTab("game");
        LoadValues();
    }

    public Task OnActivatedAsync()
    {
        LoadValues();
        return Task.CompletedTask;
    }

    private void LoadValues()
    {
        _ready = false;
        var s = _services.Settings.Current;
        NickBox.Text = s.Nickname;
        MsClientIdBox.Text = s.MicrosoftClientId;
        CfKeyBox.Text = s.CurseForgeApiKey;
        UpdateRepoBox.Text = s.UpdateRepo;

        var maxGb = Math.Max(1, HardwareInfo.MaxMemoryMb / 1024);
        MemorySlider.Maximum = maxGb;
        MemorySlider.Value = Math.Clamp(s.MemoryMb / 1024d, 1, maxGb);
        MemoryValueText.Text = $"{MemorySlider.Value:0.#} ГБ";
        MemoryMaxText.Text = $"максимум {maxGb} ГБ";
        MemoryHint.Text = $"В системе {HardwareInfo.GetTotalRamMb() / 1024} ГБ ОЗУ. Оставьте запас для системы и других программ.";
        UpdateRamPresets();

        JavaPathBox.Text = s.JavaPath;
        BuildJavaOptions();

        ParallelSlider.Value = Math.Clamp(s.MaxParallelDownloads, 1, 16);
        ParallelValueText.Text = ((int)Math.Round(ParallelSlider.Value)).ToString();

        JvmPresetCombo.ItemsSource = JvmPresets.All.Select(p => p.Name).ToList();
        var preset = JvmPresets.Find(s.JvmPresetId);
        _presetChanging = true;
        JvmPresetCombo.SelectedItem = preset.Name;
        _presetChanging = false;
        JvmHintText.Text = preset.Description + " · " + preset.Badge;
        JvmArgsBox.Text = s.JvmArgs;

        _accent = AccentNames.All.Contains(s.AccentName) ? s.AccentName : AccentNames.Mint;
        UpdateSwatches();

        MotionCombo.ItemsSource = MotionLevels.All.Select(m => MotionLevels.Display(m)).ToList();
        var motionIdx = Array.IndexOf(MotionLevels.All, s.MotionLevel);
        MotionCombo.SelectedIndex = motionIdx >= 0 ? motionIdx : 0;

        ShowMascotCheck.IsChecked = s.ShowMascot;
        HideOnPlayCheck.IsChecked = s.HideLauncherOnPlay;
        ShowConsoleCheck.IsChecked = s.ShowConsoleOnLaunch;
        SavePlacementCheck.IsChecked = s.SaveWindowPlacement;
        NewsCheck.IsChecked = s.CheckForNewsOnStartup;
        UpdatesCheck.IsChecked = s.CheckUpdatesOnStartup;

        PathsText.Text = $"Данные лаунчера: {_services.Paths.Root} · кэш: {_services.Paths.CacheRoot}";
        if (_update is null)
            UpdateStatusText.Text = $"Текущая версия: {UpdateService.CurrentVersion} · репозиторий: {_services.Updates.Repo}";
        JavaStatusText.Text = _services.Java.Runtimes.Count == 0
            ? "Java пока не найдена — лаунчер скачает нужную версию при первом запуске."
            : $"Найдено установленных Java: {_services.Java.Runtimes.Count}.";
        _ready = true;
    }

    private void BuildJavaOptions()
    {
        _javaOptions.Clear();
        _javaOptions.Add(new JavaOpt("Автоматически (подобрать подходящую)", null));
        foreach (var rt in _services.Java.Runtimes)
            _javaOptions.Add(new JavaOpt($"{rt.DisplayName} · {rt.BitText} · {rt.ShortPath}", rt.Path));
        var current = JavaPathBox.Text?.Trim();
        if (!string.IsNullOrWhiteSpace(current) && _javaOptions.All(o => !string.Equals(o.Path, current, StringComparison.OrdinalIgnoreCase)))
            _javaOptions.Add(new JavaOpt("Свой путь · " + current, current));
        JavaCombo.ItemsSource = null;
        JavaCombo.ItemsSource = _javaOptions;
        _ready = false;
        JavaCombo.SelectedItem = _javaOptions.FirstOrDefault(o => string.Equals(o.Path, current, StringComparison.OrdinalIgnoreCase)) ?? _javaOptions[0];
        _ready = true;
    }

    private void Java_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_ready) return;
        if (JavaCombo.SelectedItem is JavaOpt option)
            JavaPathBox.Text = option.Path ?? string.Empty;
    }

    private async void DetectJava_Click(object? sender, RoutedEventArgs e)
    {
        JavaStatusText.Text = "Ищем установленные версии Java…";
        try
        {
            var list = await _services.Java.DetectAsync(force: true);
            BuildJavaOptions();
            JavaStatusText.Text = list.Count == 0
                ? "Java не найдена. Лаунчер скачает нужную версию при первом запуске игры."
                : "Найдено: " + string.Join(", ", list.Select(r => "Java " + r.MajorVersion + " " + r.BitText).Distinct());
        }
        catch (Exception ex)
        {
            JavaStatusText.Text = "Не удалось выполнить поиск Java: " + ex.Message;
        }
    }

    private async void BrowseJava_Click(object? sender, RoutedEventArgs e)
    {
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null) return;
        try
        {
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Выберите javaw.exe или java.exe",
                AllowMultiple = false,
                FileTypeFilter = new[] { new FilePickerFileType("Java") { Patterns = new[] { "javaw.exe", "java.exe" } } }
            });
            var path = files.FirstOrDefault()?.TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(path)) return;
            JavaPathBox.Text = path;
            BuildJavaOptions();
        }
        catch (Exception ex)
        {
            JavaStatusText.Text = "Не удалось выбрать файл: " + ex.Message;
        }
    }

    private void Memory_Changed(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (MemoryValueText is null) return;
        MemoryValueText.Text = $"{MemorySlider.Value:0.#} ГБ";
        UpdateRamPresets();
    }

    private void UpdateRamPresets()
    {
        if (_ramPresets is null || MemorySlider is null) return;
        foreach (var b in _ramPresets)
        {
            if (b.Tag is not string raw || !double.TryParse(raw, System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var gb)) continue;
            b.Classes.Set("active", Math.Abs(MemorySlider.Value - gb) < 0.25);
        }
    }

    private void RamPreset_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string raw } || MemorySlider is null) return;
        if (!double.TryParse(raw, System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var gb)) return;
        MemorySlider.Value = Math.Clamp(gb, MemorySlider.Minimum, MemorySlider.Maximum);
    }

    private void Tab_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string key }) ShowTab(key);
    }

    private void ShowTab(string key)
    {
        foreach (var (tabKey, section) in _sections)
            section.IsVisible = string.Equals(tabKey, key, StringComparison.Ordinal);
        foreach (var tab in _tabs)
            tab.Classes.Set("active", string.Equals(tab.Tag as string, key, StringComparison.Ordinal));
    }

    private void Parallel_Changed(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (ParallelValueText is null) return;
        ParallelValueText.Text = ((int)Math.Round(ParallelSlider.Value)).ToString();
    }

    private void JvmPreset_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _presetChanging) return;
        var idx = JvmPresetCombo.SelectedIndex;
        if (idx < 0 || idx >= JvmPresets.All.Count) return;
        var preset = JvmPresets.All[idx];
        JvmArgsBox.Text = preset.Args;
        JvmHintText.Text = preset.Description + " · " + preset.Badge;
    }

    private void Accent_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string name } || !AccentNames.All.Contains(name)) return;
        _accent = name;
        UpdateSwatches();
        ThemeService.Apply(_accent);
    }

    private void UpdateSwatches()
    {
        foreach (var b in _swatches)
        {
            var active = string.Equals(b.Tag as string, _accent, StringComparison.OrdinalIgnoreCase);
            b.Classes.Set("active", active);
            if (b.Content is Icon icon) icon.IsVisible = active;
        }
    }

    private async void Save_Click(object? sender, RoutedEventArgs e)
    {
        var nick = NickBox.Text?.Trim() ?? string.Empty;
        if (!ProfileService.IsValidNickname(nick))
        {
            _services.Ui.ShowToast("Проверьте ник", "Офлайн-ник: 3–16 символов, латиница, цифры и подчёркивание.", ToastKind.Warning);
            NickBox.Focus();
            return;
        }
        var s = _services.Settings.Current;
        s.Nickname = nick;
        s.MicrosoftClientId = MsClientIdBox.Text?.Trim() ?? string.Empty;
        s.CurseForgeApiKey = CfKeyBox.Text?.Trim() ?? string.Empty;
        s.UpdateRepo = string.IsNullOrWhiteSpace(UpdateRepoBox.Text) ? UpdateServiceDefaults.Repo : UpdateRepoBox.Text.Trim();
        s.MemoryMb = (int)Math.Round(MemorySlider.Value * 1024);
        s.JavaPath = JavaPathBox.Text?.Trim() ?? string.Empty;
        var presetIdx = Math.Clamp(JvmPresetCombo.SelectedIndex, 0, JvmPresets.All.Count - 1);
        s.JvmPresetId = JvmPresets.All[presetIdx].Id;
        s.JvmArgs = JvmArgsBox.Text?.Trim() ?? string.Empty;
        s.MaxParallelDownloads = (int)Math.Round(ParallelSlider.Value);
        s.AccentName = _accent;
        var motionIdx = Math.Clamp(MotionCombo.SelectedIndex, 0, MotionLevels.All.Length - 1);
        s.MotionLevel = MotionLevels.All[motionIdx];
        s.ShowMascot = ShowMascotCheck.IsChecked == true;
        s.HideLauncherOnPlay = HideOnPlayCheck.IsChecked == true;
        s.ShowConsoleOnLaunch = ShowConsoleCheck.IsChecked == true;
        s.SaveWindowPlacement = SavePlacementCheck.IsChecked == true;
        s.CheckForNewsOnStartup = NewsCheck.IsChecked == true;
        s.CheckUpdatesOnStartup = UpdatesCheck.IsChecked == true;

        try
        {
            await _services.Settings.SaveAsync();
            ThemeService.Apply(_accent);
            if (_services.Accounts.Active is null)
            {
                try { await _services.Profile.SetNicknameAsync(nick); } catch { /* не критично */ }
            }
            _services.Ui.ShowToast("Настройки сохранены", "Изменения применены.", ToastKind.Success);
            UpdateStatusText.Text = $"Текущая версия: {UpdateService.CurrentVersion} · репозиторий: {s.UpdateRepo}";
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось сохранить настройки", ex.Message, ToastKind.Error);
        }
    }

    private void Reload_Click(object? sender, RoutedEventArgs e)
    {
        LoadValues();
        ThemeService.Apply(_services.Settings.Current.AccentName);
        _services.Ui.ShowToast("Изменения сброшены", "Показаны сохранённые настройки.", ToastKind.Info);
    }

    private async void CheckUpdates_Click(object? sender, RoutedEventArgs e)
    {
        CheckUpdatesButton.IsEnabled = false;
        InstallUpdateButton.IsVisible = false;
        _update = null;
        UpdateStatusText.Text = "Проверяем обновления на GitHub…";
        try
        {
            // Сохраним репозиторий из поля, чтобы проверка шла по актуальному адресу.
            var repo = UpdateRepoBox.Text?.Trim();
            if (!string.IsNullOrWhiteSpace(repo) && !string.Equals(repo, _services.Settings.Current.UpdateRepo, StringComparison.OrdinalIgnoreCase))
            {
                _services.Settings.Current.UpdateRepo = repo;
                await _services.Settings.SaveAsync();
            }
            var info = await _services.Updates.CheckAsync();
            if (info is null)
            {
                UpdateStatusText.Text = $"У вас последняя версия ({UpdateService.CurrentVersion}). Репозиторий: {_services.Updates.Repo}.";
                return;
            }
            _update = info;
            var notes = string.IsNullOrWhiteSpace(info.Notes) ? string.Empty : " · " + info.Notes.Replace("\r", " ").Replace("\n", " ").Trim();
            if (notes.Length > 220) notes = notes[..217] + "…";
            UpdateStatusText.Text = $"Доступно обновление {info.Version}: {info.Title}{notes}";
            InstallUpdateButton.IsVisible = !string.IsNullOrWhiteSpace(info.AssetUrl);
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = "Не удалось проверить обновления: " + ex.Message;
        }
        finally
        {
            CheckUpdatesButton.IsEnabled = true;
        }
    }

    private async void InstallUpdate_Click(object? sender, RoutedEventArgs e)
    {
        var info = _update;
        if (info is null || _updating) return;
        if (string.IsNullOrWhiteSpace(info.AssetUrl))
        {
            UIService.OpenUrl(info.PageUrl);
            return;
        }
        _updating = true;
        InstallUpdateButton.IsEnabled = false;
        try
        {
            var path = string.Empty;
            var job = new DownloadJob { Title = "Обновление лаунчера", Subtitle = info.Version, Icon = DownloadIcon.Rocket };
            await _services.Downloads.RunAsync(job, async ctx =>
            {
                path = await _services.Updates.DownloadAsync(info, ctx);
            });
            _services.Ui.ShowToast("Обновление скачано", "Лаунчер перезапустится и установит новую версию.", ToastKind.Success);
            _services.Updates.ApplyAndRestart(path);
        }
        catch (OperationCanceledException)
        {
            UpdateStatusText.Text = "Загрузка обновления отменена.";
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = "Не удалось скачать обновление: " + ex.Message;
        }
        finally
        {
            _updating = false;
            InstallUpdateButton.IsEnabled = true;
        }
    }

    private void OpenReleases_Click(object? sender, RoutedEventArgs e)
        => UIService.OpenUrl($"https://github.com/{_services.Updates.Repo}/releases");

    private void OpenRoot_Click(object? sender, RoutedEventArgs e) => UIService.OpenFolder(_services.Paths.Root);
    private void OpenInstances_Click(object? sender, RoutedEventArgs e) => UIService.OpenFolder(_services.Paths.InstancesRoot);
    private void OpenLogs_Click(object? sender, RoutedEventArgs e) => UIService.OpenFolder(_services.Paths.LogsRoot);
    private void OpenCache_Click(object? sender, RoutedEventArgs e) => UIService.OpenFolder(_services.Paths.CacheRoot);
}
