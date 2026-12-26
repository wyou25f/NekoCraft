using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;
using NekoCraft.Launcher.Theme;

namespace NekoCraft.Launcher.Pages;

public partial class SettingsPage : UserControl
{
    private readonly AppServices _services;
    private readonly DispatcherTimer _saveTimer;
    private bool _loading = true;
    private bool _updatingArgs;
    private bool _javaLoading;
    private bool _javaBusy;
    private bool _updateBusy;
    private bool _loaded;
    private UpdateInfo? _updateInfo;
    private GameInstance? _scopeInstance;

    private static readonly ThreadOption[] ThreadOptions =
        Enumerable.Range(1, 16)
            .Select(n => new ThreadOption(n, n switch
            {
                1 => "1 поток",
                >= 2 and <= 4 => $"{n} потока",
                _ => $"{n} потоков"
            }))
            .ToArray();

    private static readonly MotionOption[] MotionOptions =
    {
        new("Плавные", MotionLevels.Full),
        new("Мягкие", MotionLevels.Soft),
        new("Без анимаций", MotionLevels.Off)
    };

    public SettingsPage(AppServices services)
    {
        _services = services;
        InitializeComponent();
        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(550) };
        _saveTimer.Tick += async (_, _) =>
        {
            _saveTimer.Stop();
            await SaveNowAsync();
        };

        var totalRam = HardwareInfo.GetTotalRamMb();
        MemorySlider.Minimum = HardwareInfo.MinMemoryMb;
        MemorySlider.Maximum = Math.Max(HardwareInfo.MinMemoryMb + 1024L,
            Math.Min(HardwareInfo.MaxMemoryMb, Math.Max(2048L, totalRam / 2)));
        MemoryHintText.Text = $"Всего ОЗУ: {totalRam / 1024d:0.#} ГБ · рекомендуем до {MemorySlider.Maximum / 1024d:0.#} ГБ";
        MaxDownloadsCombo.ItemsSource = ThreadOptions;
        PresetCombo.ItemsSource = JvmPresets.All;
        MotionCombo.ItemsSource = MotionOptions;

        FillSystemInfo();
        LoadSettingsToUi();
        _loading = false;

        _services.Instances.CollectionChanged += OnInstancesChanged;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        RebuildScopes();
        if (!_loaded)
        {
            _loaded = true;
            FillSystemInfo();
            _ = RefreshCacheSizeAsync();
        }
        await DetectJavaAsync(false, false);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _saveTimer.Stop();
        if (!_loading) _ = SaveNowAsync();
    }

    private void FillSystemInfo()
    {
        var os = RuntimeInformation.OSDescription
            .Replace("Microsoft ", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim();
        SysOsText.Text = os;
        SysRamText.Text = $"{HardwareInfo.GetTotalRamMb() / 1024d:0.#} ГБ";
        SysCpuText.Text = $"{Environment.ProcessorCount} потоков";
        SysDotNetText.Text = $".NET {Environment.Version}";
        LauncherVersionText.Text = "NekoCraft " + UpdateService.CurrentVersion;
        UpdateCurrentText.Text = $"NekoCraft {UpdateService.CurrentVersion} · {_services.Updates.Repo}";
        DataPathText.Text = _services.Paths.Root;
        CachePathText.Text = _services.Paths.CacheRoot;
    }

    private void LoadSettingsToUi()
    {
        var settings = _services.Settings.Current;
        NicknameBox.Text = settings.Nickname;
        MicrosoftClientIdBox.Text = settings.MicrosoftClientId;
        SkinSourceUrlBox.Text = settings.SkinSourceUrl;
        SkinNekoRootBox.Text = settings.SkinNekoRoot;
        GitHubClientIdBox.Text = settings.GitHubClientId;
        GitHubRepoBox.Text = settings.GitHubRepo;
        CurseForgeApiKeyBox.Text = settings.CurseForgeApiKey;
        UpdateRepoBox.Text = settings.UpdateRepo;
        CheckUpdatesCheck.IsChecked = settings.CheckUpdatesOnStartup;
        SelectAccent(settings.AccentName);
        MotionCombo.SelectedItem = MotionOptions.FirstOrDefault(o => o.Value == settings.MotionLevel) ?? MotionOptions[0];
        HideLauncherCheck.IsChecked = settings.HideLauncherOnPlay;
        ShowConsoleCheck.IsChecked = settings.ShowConsoleOnLaunch;
        ShowMascotCheck.IsChecked = settings.ShowMascot;
        SavePlacementCheck.IsChecked = settings.SaveWindowPlacement;
        MaxDownloadsCombo.SelectedItem = ThreadOptions.FirstOrDefault(o => o.Value == settings.MaxParallelDownloads)
                                            ?? ThreadOptions[Math.Clamp(settings.MaxParallelDownloads - 1, 0, ThreadOptions.Length - 1)];

        var memory = Math.Clamp(settings.MemoryMb, (int)MemorySlider.Minimum, (int)MemorySlider.Maximum);
        settings.MemoryMb = memory;
        MemorySlider.Value = memory;

        RebuildScopes();
        UpdateNicknamePreview();
        UpdateMemoryLabel();
    }

    private void SelectAccent(string? name)
    {
        switch (name)
        {
            case AccentNames.Violet:
                AccentViolet.IsChecked = true;
                break;
            case AccentNames.Coral:
                AccentCoral.IsChecked = true;
                break;
            case AccentNames.Aqua:
                AccentAqua.IsChecked = true;
                break;
            case AccentNames.Amber:
                AccentAmber.IsChecked = true;
                break;
            case AccentNames.Sky:
                AccentSky.IsChecked = true;
                break;
            default:
                AccentMint.IsChecked = true;
                break;
        }
    }

    private void RebuildScopes()
    {
        var keepId = _scopeInstance?.Id;
        _loading = true;
        var options = new List<ScopeOption> { new("Все сборки", null) };
        options.AddRange(_services.Instances.Instances.Select(i => new ScopeOption(i.Name, i)));
        ScopeCombo.ItemsSource = options;
        var selected = options.FirstOrDefault(o => o.Instance?.Id == keepId) ?? options[0];
        ScopeCombo.SelectedItem = selected;
        _loading = false;
        LoadScope(selected.Instance);
    }

    private void LoadScope(GameInstance? instance)
    {
        _scopeInstance = instance;
        _loading = true;
        var settings = _services.Settings.Current;
        var usingGlobalJvm = instance is null || instance.UseGlobalJvm;

        if (instance is null)
        {
            ScopeHintText.Text = "Применяется ко всем сборкам без своих переопределений.";
            MemoryOverrideCheck.Visibility = Visibility.Collapsed;
            MemorySourceText.Text = "Для всех сборок";
        }
        else
        {
            ScopeHintText.Text = $"Только для сборки «{instance.Name}».";
            MemoryOverrideCheck.Visibility = Visibility.Visible;
            MemoryOverrideCheck.IsChecked = instance.MemoryMb is not null;
            MemorySourceText.Text = instance.MemoryMb is null
                ? "Используется глобальная память"
                : "Своя память для этой сборки";
        }

        var memory = instance?.MemoryMb ?? settings.MemoryMb;
        MemorySlider.Value = Math.Clamp(memory, (int)MemorySlider.Minimum, (int)MemorySlider.Maximum);
        MemorySlider.IsEnabled = instance is null || instance.MemoryMb is not null;

        GlobalJvmCheck.Visibility = instance is null ? Visibility.Collapsed : Visibility.Visible;
        GlobalJvmCheck.IsChecked = usingGlobalJvm;
        JvmGlobalHint.Visibility = instance is not null && usingGlobalJvm ? Visibility.Visible : Visibility.Collapsed;
        ResetScopeButton.Visibility = instance is null ? Visibility.Collapsed : Visibility.Visible;

        var preset = JvmPresets.Find(instance is null || usingGlobalJvm
            ? settings.JvmPresetId
            : instance.JvmPresetId ?? settings.JvmPresetId);
        PresetCombo.SelectedItem = preset;
        PresetCombo.IsEnabled = instance is null || !usingGlobalJvm;
        var args = instance is null || usingGlobalJvm
            ? settings.JvmArgs
            : instance.JvmArgsOverride ?? settings.JvmArgs;
        ArgsBox.Text = args ?? string.Empty;
        ArgsBox.IsEnabled = instance is null || !usingGlobalJvm;
        PresetDescriptionText.Text = preset.Description;

        _loading = false;
        UpdateMemoryLabel();
    }

    private void OnInstancesChanged(object? sender, EventArgs e)
        => Dispatcher.BeginInvoke(new Action(RebuildScopes));

    private void UpdateNicknamePreview()
    {
        var raw = NicknameBox.Text.Trim();
        ProfileAvatarText.Text = raw.Length == 0 ? "?" : char.ToUpperInvariant(raw[0]).ToString();
        var safe = _services.Settings.SafeNickname();
        NicknameHintText.Text = raw.Length == 0
            ? "Введите ник — он попадёт в игру."
            : raw.Length < 3
                ? $"Короткий ник будет заменён на {safe}."
                : $"Ник в игре: {safe}";
    }

    private void UpdateMemoryLabel()
    {
        if (MemoryValueText is null) return;
        MemoryValueText.Text = $"{MemorySlider.Value / 1024d:0.#} ГБ";
    }

    private void NicknameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        _services.Settings.Current.Nickname = NicknameBox.Text.Trim();
        UpdateNicknamePreview();
        ScheduleSave();
    }

    private void IntegrationBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        var settings = _services.Settings.Current;
        settings.MicrosoftClientId = MicrosoftClientIdBox.Text.Trim();
        settings.SkinSourceUrl = SkinSourceUrlBox.Text.Trim().TrimEnd('/');
        settings.SkinNekoRoot = SkinNekoRootBox.Text.Trim().TrimEnd('/');
        settings.GitHubClientId = GitHubClientIdBox.Text.Trim();
        settings.GitHubRepo = GitHubRepoBox.Text.Trim().Trim('/');
        settings.CurseForgeApiKey = CurseForgeApiKeyBox.Text.Trim();
        UpdateNicknamePreview();
        ScheduleSave();
    }

    private void CheckUpdates_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _services.Settings.Current.CheckUpdatesOnStartup = CheckUpdatesCheck.IsChecked == true;
        ScheduleSave();
    }

    private void UpdateRepoBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading) return;
        _services.Settings.Current.UpdateRepo = UpdateRepoBox.Text.Trim().Trim('/');
        UpdateCurrentText.Text = $"NekoCraft {UpdateService.CurrentVersion} · {_services.Updates.Repo}";
        ScheduleSave();
    }

    private async void UpdateCheck_Click(object sender, RoutedEventArgs e)
    {
        if (_updateBusy) return;
        _updateBusy = true;
        UpdateCheckButton.IsEnabled = false;
        UpdateStatusText.Text = "Проверяем GitHub Releases…";
        try
        {
            var info = await _services.Updates.CheckAsync();
            if (info is null)
            {
                _updateInfo = null;
                UpdateAvailablePanel.Visibility = Visibility.Collapsed;
                UpdateStatusText.Text = $"У вас последняя версия — NekoCraft {UpdateService.CurrentVersion}.";
                _services.Ui.ShowToast("Обновлений нет", $"Установлена последняя версия NekoCraft {UpdateService.CurrentVersion}.", ToastKind.Info);
                return;
            }

            _updateInfo = info;
            UpdateVersionText.Text = $"Доступна версия {info.Version}";
            UpdateTitleText.Text = string.IsNullOrWhiteSpace(info.Title) ? info.Tag : info.Title;
            UpdateNotesText.Text = string.IsNullOrWhiteSpace(info.Notes)
                ? "Описание релиза не заполнено."
                : info.Notes.Trim();
            UpdateInstallButtonText.Text = string.IsNullOrWhiteSpace(info.AssetUrl)
                ? "Нет файла обновления"
                : info.AssetSize > 0 ? $"Скачать и установить · {Fmt.Bytes(info.AssetSize)}" : "Скачать и установить";
            UpdateInstallButton.IsEnabled = !string.IsNullOrWhiteSpace(info.AssetUrl);
            UpdateAvailablePanel.Visibility = Visibility.Visible;
            UpdateStatusText.Text = $"На GitHub вышло обновление {info.Version}.";
            _services.Ui.ShowToast("Доступно обновление", $"NekoCraft {info.Version} уже на GitHub.", ToastKind.Success);
        }
        catch (UpdateCheckException ex)
        {
            UpdateStatusText.Text = ex.Message;
            _services.Ui.ShowToast("Не удалось проверить обновления", ex.Message, ToastKind.Warning);
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = "Ошибка проверки обновлений: " + Fmt.WithoutCodes(ex.Message);
            _services.Ui.ShowToast("Не удалось проверить обновления", Fmt.WithoutCodes(ex.Message), ToastKind.Error);
        }
        finally
        {
            _updateBusy = false;
            UpdateCheckButton.IsEnabled = true;
        }
    }

    private async void UpdateInstall_Click(object sender, RoutedEventArgs e)
    {
        var info = _updateInfo;
        if (_updateBusy || info is null || string.IsNullOrWhiteSpace(info.AssetUrl)) return;
        _updateBusy = true;
        UpdateInstallButton.IsEnabled = false;
        UpdateProgressPanel.Visibility = Visibility.Visible;
        UpdateProgressBar.IsIndeterminate = true;
        UpdateProgressBar.Value = 0;
        UpdateProgressText.Text = "Скачиваем обновление…";
        UpdateProgressPercentText.Text = string.Empty;
        _services.Downloads.Updated += OnUpdateDownloadUpdated;

        try
        {
            string? archive = null;
            var job = new DownloadJob
            {
                Title = "Обновление лаунчера",
                Subtitle = $"NekoCraft {info.Version}",
                Icon = DownloadIcon.Rocket
            };
            await _services.Downloads.RunAsync(job, async ctx =>
            {
                ctx.SetPhase("Скачиваем обновление…");
                archive = await _services.Updates.DownloadAsync(info, ctx);
            });
            if (archive is null) return;

            UpdateStatusText.Text = "Устанавливаем обновление и перезапускаем лаунчер…";
            _services.Ui.ShowToast("Обновление скачано", "Лаунчер закроется и перезапустится с новой версией.", ToastKind.Success);
            _services.Updates.ApplyAndRestart(archive);
            await Task.Delay(900);
            Application.Current.Shutdown();
        }
        catch (OperationCanceledException)
        {
            UpdateStatusText.Text = "Загрузка обновления отменена.";
            _services.Ui.ShowToast("Обновление отменено", "Файлы обновления не применены.", ToastKind.Info);
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = "Не удалось установить обновление: " + Fmt.WithoutCodes(ex.Message);
            _services.Ui.ShowToast("Не удалось обновить лаунчер", Fmt.WithoutCodes(ex.Message), ToastKind.Error);
        }
        finally
        {
            _services.Downloads.Updated -= OnUpdateDownloadUpdated;
            _updateBusy = false;
            UpdateInstallButton.IsEnabled = true;
            UpdateProgressPanel.Visibility = Visibility.Collapsed;
        }
    }

    private void OnUpdateDownloadUpdated(object? sender, EventArgs e)
    {
        var job = _services.Downloads.ActiveJob;
        if (job is null || !job.Title.StartsWith("Обновление", StringComparison.Ordinal)) return;
        UpdateProgressText.Text = string.IsNullOrWhiteSpace(job.Phase) ? job.Title : job.Phase;
        UpdateProgressPercentText.Text = job.IsIndeterminate ? string.Empty : job.PercentText;
        UpdateProgressBar.IsIndeterminate = job.IsIndeterminate;
        UpdateProgressBar.Value = job.ProgressValue;
    }

    private void Accent_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string accent }) return;
        if (!AccentNames.All.Contains(accent)) return;
        _services.Settings.Current.AccentName = accent;
        ThemeManager.ApplyAccent(accent);
        ScheduleSave();
    }

    private void Toggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var settings = _services.Settings.Current;
        settings.HideLauncherOnPlay = HideLauncherCheck.IsChecked == true;
        settings.ShowConsoleOnLaunch = ShowConsoleCheck.IsChecked == true;
        settings.ShowMascot = ShowMascotCheck.IsChecked == true;
        settings.SaveWindowPlacement = SavePlacementCheck.IsChecked == true;
        ScheduleSave();
    }

    private void MotionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || MotionCombo.SelectedItem is not MotionOption option) return;
        _services.Settings.Current.MotionLevel = option.Value;
        ThemeManager.ApplyMotion(option.Value);
        ScheduleSave();
    }

    private void ScopeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (ScopeCombo.SelectedItem is not ScopeOption option) return;
        LoadScope(option.Instance);
    }

    private void MemorySlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        UpdateMemoryLabel();
        if (_loading) return;
        var memory = (int)Math.Round(MemorySlider.Value);
        if (_scopeInstance is { } instance)
        {
            if (MemoryOverrideCheck.IsChecked != true) return;
            instance.MemoryMb = memory;
        }
        else
        {
            _services.Settings.Current.MemoryMb = memory;
        }
        ScheduleSave();
    }

    private void MemoryOverride_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || _scopeInstance is not { } instance) return;
        var own = MemoryOverrideCheck.IsChecked == true;
        instance.MemoryMb = own ? (int)Math.Round(MemorySlider.Value) : null;
        MemorySlider.IsEnabled = own;
        MemorySourceText.Text = own ? "Своя память для этой сборки" : "Используется глобальная память";
        if (!own)
            MemorySlider.Value = Math.Clamp(_services.Settings.Current.MemoryMb,
                (int)MemorySlider.Minimum, (int)MemorySlider.Maximum);
        ScheduleSave();
    }

    private void GlobalJvm_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading || _scopeInstance is not { } instance) return;
        if (GlobalJvmCheck.IsChecked == true)
        {
            instance.UseGlobalJvm = true;
        }
        else
        {
            instance.UseGlobalJvm = false;
            instance.JvmPresetId ??= _services.Settings.Current.JvmPresetId;
            instance.JvmArgsOverride ??= _services.Settings.Current.JvmArgs;
        }
        ScheduleSave();
        LoadScope(instance);
    }

    private void PresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || _updatingArgs) return;
        if (PresetCombo.SelectedItem is not JvmPreset preset) return;
        PresetDescriptionText.Text = preset.Description;
        if (preset.Id != JvmPresets.Custom.Id)
        {
            _updatingArgs = true;
            ArgsBox.Text = preset.Args;
            _updatingArgs = false;
        }
        ApplyJvm(preset, ArgsBox.Text);
    }

    private void ArgsBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading || _updatingArgs) return;
        if (PresetCombo.SelectedItem is JvmPreset preset &&
            preset.Id != JvmPresets.Custom.Id &&
            !string.Equals(preset.Args, ArgsBox.Text, StringComparison.Ordinal))
        {
            _updatingArgs = true;
            PresetCombo.SelectedItem = JvmPresets.Custom;
            _updatingArgs = false;
        }
        PresetDescriptionText.Text = JvmPresets.Custom.Description;
        ApplyJvm(JvmPresets.Custom, ArgsBox.Text);
    }

    private void ApplyJvm(JvmPreset preset, string args)
    {
        if (_scopeInstance is { UseGlobalJvm: false } instance)
        {
            instance.JvmPresetId = preset.Id;
            instance.JvmArgsOverride = args;
        }
        else
        {
            _services.Settings.Current.JvmPresetId = preset.Id;
            _services.Settings.Current.JvmArgs = args;
        }
        ScheduleSave();
    }

    private async void ResetScope_Click(object sender, RoutedEventArgs e)
    {
        if (_scopeInstance is not { } instance) return;
        instance.MemoryMb = null;
        instance.UseGlobalJvm = true;
        instance.JvmPresetId = null;
        instance.JvmArgsOverride = null;
        LoadScope(instance);
        await SaveNowAsync();
        _services.Ui.ShowToast("Сброшено", "Сборка снова использует глобальные настройки.", ToastKind.Info);
    }

    private void MaxDownloadsCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || MaxDownloadsCombo.SelectedItem is not ThreadOption option) return;
        _services.Settings.Current.MaxParallelDownloads = option.Value;
        ScheduleSave();
    }

    private async Task DetectJavaAsync(bool force, bool announce)
    {
        if (_javaBusy) return;
        _javaBusy = true;
        JavaDetectButton.IsEnabled = false;
        JavaStatusText.Text = "Ищем установленные версии Java…";
        try
        {
            var runtimes = await _services.Java.DetectAsync(force);
            PopulateJava(runtimes);
            if (announce)
            {
                _services.Ui.ShowToast("Проверка Java",
                    runtimes.Count == 0 ? "Java не найдена — можно скачать Temurin ниже." : $"Найдено версий: {runtimes.Count}.",
                    runtimes.Count == 0 ? ToastKind.Warning : ToastKind.Success);
            }
        }
        catch (Exception ex)
        {
            JavaStatusText.Text = "Не удалось проверить Java";
            if (announce) _services.Ui.ShowToast("Ошибка проверки Java", Fmt.WithoutCodes(ex.Message), ToastKind.Error);
        }
        finally
        {
            _javaBusy = false;
            JavaDetectButton.IsEnabled = true;
        }
    }

    private void PopulateJava(IReadOnlyList<JavaRuntime> runtimes)
    {
        _javaLoading = true;
        var choices = new List<JavaChoice>
        {
            new("Автоматически", "Подбирается под версию игры", null)
        };
        choices.AddRange(runtimes.Select(r => new JavaChoice(r.DisplayName, r.ShortPath, r.Path)));

        var explicitPath = JavaService.NormalizeJavaPath(_services.Settings.Current.JavaPath);
        if (!string.IsNullOrWhiteSpace(explicitPath) &&
            !choices.Any(c => string.Equals(c.Path, explicitPath, StringComparison.OrdinalIgnoreCase)))
        {
            choices.Add(new JavaChoice("Своя Java", explicitPath, explicitPath));
        }

        JavaCombo.ItemsSource = choices;
        JavaCombo.SelectedItem = choices.FirstOrDefault(c =>
            !string.IsNullOrWhiteSpace(c.Path) &&
            string.Equals(c.Path, explicitPath, StringComparison.OrdinalIgnoreCase)) ?? choices[0];
        _javaLoading = false;

        JavaStatusText.Text = runtimes.Count == 0
            ? "Java не найдена — скачайте Temurin ниже."
            : "Найдено: " + string.Join(", ", runtimes.Select(r => r.MajorVersion)
                .Distinct().OrderBy(v => v).Select(v => "Java " + v));
        SysJavaText.Text = runtimes.Count == 0
            ? "не найдена"
            : runtimes.OrderByDescending(r => r.MajorVersion).First().DisplayName;
        UpdateJavaHint();
    }

    private void UpdateJavaHint()
    {
        if (JavaCombo.SelectedItem is not JavaChoice choice)
        {
            JavaHintText.Text = "Подберём подходящую Java автоматически под версию игры.";
            return;
        }
        JavaHintText.Text = choice.Path is null
            ? "Подберём подходящую Java автоматически под версию игры."
            : "Путь: " + choice.Path;
    }

    private void JavaCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_javaLoading) return;
        if (JavaCombo.SelectedItem is not JavaChoice choice) return;
        _services.Settings.Current.JavaPath = choice.Path ?? string.Empty;
        UpdateJavaHint();
        ScheduleSave();
    }

    private void JavaDetect_Click(object sender, RoutedEventArgs e) => _ = DetectJavaAsync(true, true);

    private async void InstallJava_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string tag } || !int.TryParse(tag, out var major)) return;
        if (_javaBusy) return;
        if (_services.Downloads.ActiveJob is { IsRunning: true })
        {
            _services.Ui.ShowToast("Идёт загрузка", "Дождитесь завершения текущей задачи.", ToastKind.Warning);
            return;
        }

        _javaBusy = true;
        JavaDetectButton.IsEnabled = false;
        SetJavaButtonsEnabled(false);
        JavaProgressPanel.Visibility = Visibility.Visible;
        JavaProgressText.Text = $"Скачиваем Java {major}…";
        JavaProgressPercentText.Text = string.Empty;
        JavaProgressBar.IsIndeterminate = true;
        JavaProgressBar.Value = 0;
        _services.Downloads.Updated += OnJavaDownloadUpdated;

        try
        {
            var runtime = await _services.Java.InstallTemurinAsync(major, _services.Downloads);
            var runtimes = await _services.Java.DetectAsync(true);
            PopulateJava(runtimes);
            JavaStatusText.Text = $"Java {major} установлена";
            _services.Ui.ShowToast("Java установлена", $"{runtime.DisplayName} · {runtime.ShortPath}", ToastKind.Success);
        }
        catch (OperationCanceledException)
        {
            _services.Ui.ShowToast("Загрузка отменена", "Java не установлена.", ToastKind.Info);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось установить Java", Fmt.WithoutCodes(ex.Message), ToastKind.Error);
        }
        finally
        {
            _services.Downloads.Updated -= OnJavaDownloadUpdated;
            _javaBusy = false;
            JavaDetectButton.IsEnabled = true;
            SetJavaButtonsEnabled(true);
            JavaProgressPanel.Visibility = Visibility.Collapsed;
        }
    }

    private void SetJavaButtonsEnabled(bool enabled)
    {
        InstallJava8Button.IsEnabled = enabled;
        InstallJava11Button.IsEnabled = enabled;
        InstallJava16Button.IsEnabled = enabled;
        InstallJava17Button.IsEnabled = enabled;
        InstallJava21Button.IsEnabled = enabled;
        InstallJava25Button.IsEnabled = enabled;
    }

    private void OnJavaDownloadUpdated(object? sender, EventArgs e)
    {
        var job = _services.Downloads.ActiveJob;
        if (job is null || !job.Title.StartsWith("Java ", StringComparison.Ordinal)) return;
        JavaProgressText.Text = string.IsNullOrWhiteSpace(job.Phase) ? job.Title : job.Phase;
        JavaProgressPercentText.Text = job.IsIndeterminate ? string.Empty : job.PercentText;
        JavaProgressBar.IsIndeterminate = job.IsIndeterminate;
        JavaProgressBar.Value = job.ProgressValue;
    }

    private async Task RefreshCacheSizeAsync()
    {
        try
        {
            var size = await Task.Run(() => InstanceService.DirectorySize(_services.Paths.CacheRoot));
            CacheSizeText.Text = Fmt.Bytes(size);
        }
        catch
        {
            CacheSizeText.Text = "—";
        }
    }

    private void ScheduleSave()
    {
        if (_loading) return;
        SaveStateText.Text = "Сохраняем…";
        SaveDot.Fill = (Brush)FindResource("WarningBrush");
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private async Task SaveNowAsync()
    {
        if (_loading) return;
        try
        {
            await _services.Instances.SaveAsync();
            await _services.Settings.SaveAsync();
            await _services.Accounts.SyncActiveOfflineFromSettingsAsync();
            SaveStateText.Text = "Сохранено в " + DateTime.Now.ToString("HH:mm");
            SaveDot.Fill = (Brush)FindResource("SuccessBrush");
        }
        catch (Exception ex)
        {
            SaveStateText.Text = "Не удалось сохранить";
            SaveDot.Fill = (Brush)FindResource("DangerBrush");
            _services.Ui.ShowToast("Настройки не сохранены", Fmt.WithoutCodes(ex.Message), ToastKind.Error);
        }
    }

    private void OpenCache_Click(object sender, RoutedEventArgs e) => UIService.OpenFolder(_services.Paths.CacheRoot);

    private void OpenData_Click(object sender, RoutedEventArgs e) => UIService.OpenFolder(_services.Paths.Root);

    private void OpenMinecraft_Click(object sender, RoutedEventArgs e) => UIService.OpenUrl("https://www.minecraft.net/");

    private void OpenModrinth_Click(object sender, RoutedEventArgs e) => UIService.OpenUrl("https://modrinth.com/");

    private void OpenFabric_Click(object sender, RoutedEventArgs e) => UIService.OpenUrl("https://fabricmc.net/");

    private void OpenForge_Click(object sender, RoutedEventArgs e) => UIService.OpenUrl("https://files.minecraftforge.net/");

    private void OpenOptiFine_Click(object sender, RoutedEventArgs e) => UIService.OpenUrl("https://optifine.net/downloads");

    private sealed record ScopeOption(string Label, GameInstance? Instance);
    private sealed record ThreadOption(int Value, string Label);
    private sealed record MotionOption(string Label, string Value);
    private sealed record JavaChoice(string Label, string Detail, string? Path);
}
