using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Dialogs;

public partial class InstallDialog : Controls.DialogBase
{
    private readonly AppServices _services;
    private readonly ModrinthProject _project;
    private readonly CatalogKind _kind;
    private CancellationTokenSource? _fileCts;
    private ModrinthVersionFile? _file;
    private string? _existingInTarget;
    private readonly List<(GameInstance Instance, string Path)> _otherCopies = new();
    private List<ResolvedDependency> _dependencies = new();
    private List<ModrinthProject> _compatible = new();
    private CancellationTokenSource? _extrasCts;
    private Task _extrasTask = Task.CompletedTask;
    private bool _initializing;
    private bool _busy;
    private bool _loaded;

    public InstallDialog(AppServices services, ModrinthProject project, CatalogKind kind)
    {
        _services = services;
        _project = project;
        _kind = kind;
        InitializeComponent();

        ProjectTitle.Text = project.Title;
        ProjectAuthor.Text = string.IsNullOrWhiteSpace(project.Author) ? "автор неизвестен" : "от " + project.Author;
        ProjectDescription.Text = project.Description;
        ProjectIcon.Url = project.IconUrl;
        ProjectIcon.FallbackText = project.Initial;

        _initializing = true;
        var instances = _services.Instances.Instances;
        TargetCombo.ItemsSource = instances;
        var selected = _services.Instances.Selected;
        if (selected is null || !CanInstallTo(selected))
        {
            var preferredVersion = selected?.MinecraftVersion;
            selected = instances.FirstOrDefault(i =>
                           CanInstallTo(i) &&
                           string.Equals(i.MinecraftVersion, preferredVersion, StringComparison.OrdinalIgnoreCase))
                       ?? instances.FirstOrDefault(CanInstallTo);
        }
        TargetCombo.SelectedItem = selected ?? _services.Instances.Selected ?? instances.FirstOrDefault();
        _initializing = false;

        if (_kind == CatalogKind.Modpack)
        {
            // Модпак всегда разворачивается в новую сборку — выбирать цель не нужно.
            TargetLabel.Visibility = Visibility.Collapsed;
            TargetCombo.Visibility = Visibility.Collapsed;
            FooterNote.Text = "Модпак создаст новую сборку.";
        }

        _services.Downloads.Updated += Downloads_Updated;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public GameInstance? Target => TargetCombo.SelectedItem as GameInstance;

    /// <summary>Куда в итоге установился файл: выбранная сборка или новая сборка модпака.</summary>
    public GameInstance? Result { get; private set; }

    private bool CanInstallTo(GameInstance instance) => _kind switch
    {
        CatalogKind.ResourcePack => true,
        CatalogKind.Shader => true,
        CatalogKind.Modpack => true,
        _ => instance.Loader.SupportsMods()
    };

    public override bool CloseOnScrimClick => false;

    /// <summary>Для скриншотов: переключить целевую сборку и перечитать файл.</summary>
    public void PreviewTarget(string instanceName)
    {
        if (TargetCombo.ItemsSource is not IEnumerable<GameInstance> instances) return;
        var target = instances.FirstOrDefault(i => string.Equals(i.Name, instanceName, StringComparison.OrdinalIgnoreCase));
        if (target is null) return;
        _initializing = true;
        TargetCombo.SelectedItem = target;
        _initializing = false;
        _ = LoadFileAsync();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_loaded) return;
        _loaded = true;
        await LoadFileAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _services.Downloads.Updated -= Downloads_Updated;
        _fileCts?.Cancel();
        _fileCts?.Dispose();
        _fileCts = null;
        if (_busy) _services.Downloads.CancelActive();
    }

    private async Task LoadFileAsync()
    {
        _fileCts?.Cancel();
        _fileCts?.Dispose();
        _fileCts = null;
        _extrasCts?.Cancel();
        _extrasCts?.Dispose();
        _extrasCts = null;
        _extrasTask = Task.CompletedTask;
        _dependencies = new();
        _compatible = new();
        DependenciesList.ItemsSource = null;
        CompatibleList.ItemsSource = null;
        _file = null;
        _existingInTarget = null;
        _otherCopies.Clear();
        InstallButton.IsEnabled = false;
        FilePanel.Visibility = Visibility.Collapsed;
        DepsPanel.Visibility = Visibility.Collapsed;
        CompatPanel.Visibility = Visibility.Collapsed;
        DuplicatePanel.Visibility = Visibility.Collapsed;
        ErrorPanel.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Collapsed;
        InstallButtonText.Text = "Ищем версию…";

        var target = Target;
        GameInstance? lookupTarget = target;
        if (_kind == CatalogKind.Modpack)
        {
            // У модпака нет своей папки: версия выбирается без привязки к сборке.
            lookupTarget = new GameInstance { MinecraftVersion = string.Empty, Loader = LoaderKind.Vanilla };
        }
        else if (target is null)
        {
            ShowError("Сначала создайте сборку или выберите существующую.");
            InstallButtonText.Text = "Скачать";
            return;
        }

        if (_kind == CatalogKind.Mod && target is not null && !target.Loader.SupportsMods())
        {
            ShowError(target.Loader == LoaderKind.OptiFine
                ? "OptiFine улучшает графику, но не загружает моды. Создайте сборку с Forge или Fabric."
                : "В ванильную сборку нельзя установить моды. Создайте сборку с Forge или Fabric.");
            InstallButtonText.Text = "Скачать";
            return;
        }

        var cts = new CancellationTokenSource();
        _fileCts = cts;
        try
        {
            var file = _project.Source == CatalogSource.CurseForge && int.TryParse(_project.ProjectId, out var cfModId)
                ? await _services.CurseForge.GetBestFileAsync(cfModId, lookupTarget!, _kind, cts.Token)
                : await _services.Modrinth.GetBestFileAsync(_project.ProjectId, lookupTarget!, _kind, cts.Token);
            if (cts.IsCancellationRequested || IsFinished) return;
            _file = file;
            if (_kind == CatalogKind.Modpack || target is null) ShowModpackFile(file);
            else ShowFile(target, file);
        }
        catch (OperationCanceledException)
        {
            /* диалог закрыт или цель заменена */
        }
        catch (NoCompatibleVersionException ex)
        {
            if (cts.IsCancellationRequested || IsFinished) return;
            ShowError(ex.Message);
            InstallButtonText.Text = "Скачать";
        }
        catch (Exception ex)
        {
            if (cts.IsCancellationRequested || IsFinished) return;
            ShowError("Не удалось найти файл: " + Fmt.WithoutCodes(ex.Message));
            InstallButtonText.Text = "Скачать";
        }
    }

    private void ShowFileInfo(ModrinthVersionFile file)
    {
        FilePanel.Visibility = Visibility.Visible;
        FileNameText.Text = file.FileName;
        FileVersionText.Text = string.IsNullOrWhiteSpace(file.VersionNumber)
            ? "Версия не указана"
            : $"Версия {file.VersionNumber}";
        FileSizeText.Text = file.SizeText;
        FileTypeText.Text = file.VersionType switch
        {
            "beta" => "Бета",
            "alpha" => "Альфа",
            _ => "Релиз"
        };

        var (typeBrush, typeSoft) = file.VersionType switch
        {
            "beta" => ("WarningBrush", "WarningSoftBrush"),
            "alpha" => ("DangerBrush", "DangerSoftBrush"),
            _ => ("AccentBrush", "AccentGhostBrush")
        };
        FileTypeText.Foreground = (Brush)FindResource(typeBrush);
        FileTypeBadge.Background = (Brush)FindResource(typeSoft);
        FileTypeBadge.BorderBrush = (Brush)FindResource(typeBrush);
        FileTypeBadge.BorderThickness = new Thickness(1);
    }

    private void ShowModpackFile(ModrinthVersionFile file)
    {
        ShowFileInfo(file);
        _existingInTarget = null;
        _otherCopies.Clear();
        DepsPanel.Visibility = Visibility.Collapsed;
        CompatPanel.Visibility = Visibility.Collapsed;
        FileStatusText.Text = "Будет создана новая сборка: файлы модпака и overrides распакуются в её папку. " +
                              "Версия игры и загрузчик возьмутся из индекса модпака.";
        DuplicatePanel.Visibility = Visibility.Collapsed;
        FooterNote.Text = "Модпак создаст новую сборку со своей версией игры и загрузчиком.";
        InstallButtonText.Text = $"Создать сборку · {file.SizeText}";
        InstallButton.IsEnabled = !_busy;
    }

    private void ShowFile(GameInstance target, ModrinthVersionFile file)
    {
        ShowFileInfo(file);

        var destination = ModrinthService.InstallPath(target, _kind, file.FileName);
        _existingInTarget = ModrinthService.FindExistingCopy(target, _kind, file.FileName);
        _otherCopies.Clear();
        foreach (var other in _services.Instances.Instances)
        {
            if (ReferenceEquals(other, target)) continue;
            var path = ModrinthService.FindExistingCopy(other, _kind, file.FileName);
            if (path is not null) _otherCopies.Add((other, path));
        }

        var installed = _existingInTarget is not null;
        var noun = _kind.TitleCase();
        var lines = new List<string>
        {
            installed
                ? "Файл уже установлен в выбранную сборку — при установке он будет заменён."
                : $"Будет сохранён в папку {_kind.Folder()} сборки «{target.Name}»."
        };
        if (_kind == CatalogKind.Mod && file.RequiredDependencies > 0)
            lines.Add($"Обязательные зависимости ({file.RequiredDependencies}) проверим и скачаем автоматически.");
        if (_kind == CatalogKind.Shader)
            lines.Add("Чтобы шейдеры заработали в игре, нужен Iris или OptiFine.");
        FileStatusText.Text = string.Join(" ", lines);

        DuplicatePanel.Visibility = Visibility.Collapsed;
        if (installed || _otherCopies.Count > 0)
        {
            var notice = new List<string>();
            if (installed)
            {
                var existingLength = 0L;
                try { existingLength = new FileInfo(_existingInTarget!).Length; } catch { /* ignored */ }
                DuplicateTitle.Text = "Уже установлено в этой сборке";
                notice.Add(file.Size > 0 && existingLength > 0 && existingLength != file.Size
                    ? $"{noun} «{file.FileName}» уже установлен в сборке «{target.Name}», но размер отличается ({Fmt.Bytes(existingLength)} вместо {file.SizeText}). При переустановке файл будет заменён."
                    : $"{noun} «{file.FileName}» уже установлен в сборке «{target.Name}». При переустановке файл будет заменён.");
            }
            else
            {
                DuplicateTitle.Text = "Файл уже есть в другой сборке";
            }

            if (_otherCopies.Count > 0)
            {
                var names = string.Join(", ", _otherCopies.Select(c => $"«{c.Instance.Name}»"));
                notice.Add(installed
                    ? $"Кроме того, файл есть в других сборках: {names}."
                    : $"«{file.FileName}» уже установлен в: {names}. В сборке «{target.Name}» его ещё нет — установка создаст копию.");
            }

            DuplicateText.Text = string.Join(Environment.NewLine, notice);
            DuplicatePanel.Visibility = Visibility.Visible;
        }

        InstallButtonText.Text = installed ? $"Переустановить · {file.SizeText}" : $"Скачать · {file.SizeText}";
        InstallButton.IsEnabled = !_busy;
        FooterNote.Text = _kind switch
        {
            CatalogKind.Mod => "Моды и их обязательные зависимости скачаются автоматически.",
            CatalogKind.Shader => "Шейдеры работают через Iris или OptiFine.",
            _ => "Ресурспак подойдёт любой сборке этой версии."
        };
        StartExtras(target, file);
    }

    private void StartExtras(GameInstance target, ModrinthVersionFile file)
    {
        _extrasCts?.Cancel();
        _extrasCts?.Dispose();
        var cts = new CancellationTokenSource();
        _extrasCts = cts;
        _dependencies = new();
        _compatible = new();
        DependenciesList.ItemsSource = null;
        CompatibleList.ItemsSource = null;
        DepsPanel.Visibility = Visibility.Collapsed;
        CompatPanel.Visibility = Visibility.Collapsed;
        _extrasTask = LoadExtrasAsync(target, file, cts.Token);
    }

    private async Task LoadExtrasAsync(GameInstance target, ModrinthVersionFile file, CancellationToken ct)
    {
        try
        {
            var isMod = _kind == CatalogKind.Mod;
            if (isMod)
            {
                DepsLoadingText.Visibility = Visibility.Visible;
                DependenciesList.Visibility = Visibility.Collapsed;
                DepsEmptyText.Visibility = Visibility.Collapsed;
                DepsSummaryText.Text = string.Empty;
                DepsTitleText.Text = "Зависимости";
                DepsPanel.Visibility = Visibility.Visible;
            }
            if (_kind != CatalogKind.Modpack)
            {
                CompatTitleText.Text = _kind switch
                {
                    CatalogKind.Mod => "Ещё совместимые моды",
                    CatalogKind.Shader => "Другие шейдеры для этой версии",
                    _ => "Другие ресурспаки для этой версии"
                };
                CompatLoadingText.Visibility = Visibility.Visible;
                CompatibleList.Visibility = Visibility.Collapsed;
                CompatEmptyText.Visibility = Visibility.Collapsed;
                CompatPanel.Visibility = Visibility.Visible;
            }

            var depsTask = isMod
                ? _project.Source == CatalogSource.CurseForge
                    ? _services.CurseForge.ResolveDependenciesAsync(file, target, ct)
                    : _services.Modrinth.ResolveDependenciesAsync(file, target, ct)
                : Task.FromResult(new List<ResolvedDependency>());
            var compatTask = _kind != CatalogKind.Modpack
                ? _services.Modrinth.GetCompatibleAsync(_kind, target,
                    _project.Source == CatalogSource.Modrinth ? _project.ProjectId : null, 4, ct)
                : Task.FromResult(new List<ModrinthProject>());

            if (isMod) await ApplyDependenciesAsync(depsTask, ct);
            if (_kind != CatalogKind.Modpack) await ApplyCompatibleAsync(compatTask, ct);
        }
        catch (OperationCanceledException)
        {
            /* цель сменилась или диалог закрыт */
        }
        catch
        {
            /* подсказки не критичны для установки */
        }
    }

    private async Task ApplyDependenciesAsync(Task<List<ResolvedDependency>> task, CancellationToken ct)
    {
        var list = await task;
        if (ct.IsCancellationRequested) return;
        _dependencies = list;
        DepsLoadingText.Visibility = Visibility.Collapsed;

        var need = list.Count(d => d.NeedsDownload);
        var installed = list.Count(d => d.AlreadyInstalled);
        var problems = list.Count(d => d.Problem is not null);

        if (list.Count == 0)
        {
            DepsEmptyText.Visibility = Visibility.Visible;
            DepsSummaryText.Text = "не требуются";
            return;
        }

        DependenciesList.ItemsSource = list.Take(6).ToList();
        DependenciesList.Visibility = Visibility.Visible;

        var summary = new List<string>();
        if (need > 0) summary.Add($"скачаем {need}");
        if (installed > 0) summary.Add($"уже есть {installed}");
        if (problems > 0) summary.Add($"не найдено {problems}");
        var hidden = list.Count - 6;
        DepsSummaryText.Text = string.Join(" · ", summary) + (hidden > 0 ? $" · ещё {hidden}" : string.Empty);
        DepsSummaryText.ToolTip = list.Count > 6 && hidden > 0
            ? "Ещё зависимости: " + string.Join(", ", list.Skip(6).Select(d => d.Title))
            : null;
        if (problems > 0)
            DepsTitleText.Text = "Зависимости · часть не найдена";
    }

    private async Task ApplyCompatibleAsync(Task<List<ModrinthProject>> task, CancellationToken ct)
    {
        var list = await task;
        if (ct.IsCancellationRequested) return;
        _compatible = list;
        CompatLoadingText.Visibility = Visibility.Collapsed;
        if (list.Count == 0)
        {
            CompatEmptyText.Visibility = Visibility.Visible;
            return;
        }
        CompatibleList.ItemsSource = list;
        CompatibleList.Visibility = Visibility.Visible;
    }

    private void Compat_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: ModrinthProject project })
            UIService.OpenUrl(project.ProjectUrl);
    }

    private async void TargetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || _busy) return;
        await LoadFileAsync();
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || _file is null) return;
        if (_kind == CatalogKind.Modpack)
        {
            await InstallModpackAsync(_file);
            return;
        }
        if (Target is not { } target) return;
        if (_services.Downloads.ActiveJob is { IsRunning: true })
        {
            _services.Ui.ShowToast("Идёт загрузка", "Дождитесь завершения текущей задачи или отмените её внизу окна.", ToastKind.Warning);
            return;
        }

        var file = _file;
        var destination = ModrinthService.InstallPath(target, _kind, file.FileName);
        var existing = ModrinthService.FindExistingCopy(target, _kind, file.FileName);
        if (existing is not null)
        {
            var label = _kind.TitleCase();
            var replace = await _services.Ui.ConfirmAsync("Уже установлено в этой сборке",
                $"{label} «{file.FileName}» уже установлен в сборке «{target.Name}». Заменить его выбранной версией?",
                "Переустановить", danger: false);
            if (!replace || IsFinished) return;
            if (_file != file || !ReferenceEquals(Target, target)) return;
        }

        // Дожидаемся проверки зависимостей, чтобы скачать всё нужное одной задачей.
        if (_kind == CatalogKind.Mod)
        {
            InstallButton.IsEnabled = false;
            InstallButtonText.Text = "Проверяем зависимости…";
            try { await _extrasTask; } catch { /* ignored */ }
            if (IsFinished || _file != file || !ReferenceEquals(Target, target)) return;
        }
        var dependencies = _kind == CatalogKind.Mod ? _dependencies : new List<ResolvedDependency>();
        var depFiles = dependencies
            .Where(d => d.NeedsDownload && d.File is not null)
            .Select(d => d.File!)
            .ToList();
        var depProblems = dependencies.Where(d => d.Problem is not null).Select(d => d.Title).ToList();

        try
        {
            if (File.Exists(destination)) File.Delete(destination);
            if (existing is not null && !string.Equals(existing, destination, StringComparison.OrdinalIgnoreCase)
                && File.Exists(existing))
                File.Delete(existing);
        }
        catch (Exception ex)
        {
            ShowError("Не удалось заменить существующий файл: " + Fmt.WithoutCodes(ex.Message));
            return;
        }

        _busy = true;
        InstallButton.IsEnabled = false;
        TargetCombo.IsEnabled = false;
        CancelButton.Content = "Отменить загрузку";
        ProgressPanel.Visibility = Visibility.Visible;
        ProgressPhaseText.Text = "Скачиваем файл…";
        ProgressPercentText.Text = string.Empty;
        DownloadProgress.IsIndeterminate = true;
        DownloadProgress.Value = 0;
        InstallButtonText.Text = "Скачиваем…";
        ErrorPanel.Visibility = Visibility.Collapsed;

        var job = new DownloadJob
        {
            Title = _kind switch
            {
                CatalogKind.Mod => "Установка мода",
                CatalogKind.Shader => "Установка шейдера",
                _ => "Установка ресурспака"
            },
            Subtitle = _project.Title,
            Icon = _kind == CatalogKind.Mod ? DownloadIcon.Mod : DownloadIcon.Pack
        };

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            await _services.Downloads.RunAsync(job, async ctx =>
            {
                ctx.SetPhase("Скачиваем " + file.FileName);
                ctx.SetTotal(file.Size + depFiles.Sum(d => d.Size));
                await ctx.DownloadFileAsync(file.Url, destination, file.Size, file.Sha1);
                foreach (var dep in depFiles)
                {
                    ctx.SetPhase("Зависимость · " + dep.FileName);
                    var depDestination = ModrinthService.InstallPath(target, CatalogKind.Mod, dep.FileName);
                    Directory.CreateDirectory(Path.GetDirectoryName(depDestination)!);
                    await ctx.DownloadFileAsync(dep.Url, depDestination, dep.Size, dep.Sha1);
                }
            });

            _busy = false;
            Result = target;
            var message = $"{_project.Title} · {target.Name}";
            if (depFiles.Count > 0) message += $" · зависимостей: {depFiles.Count}";
            if (depProblems.Count > 0) message += $" · не найдено: {string.Join(", ", depProblems.Take(3))}";
            _services.Ui.ShowToast("Установлено", message, depProblems.Count > 0 ? ToastKind.Warning : ToastKind.Success);
            Finish(true);
        }
        catch (OperationCanceledException)
        {
            if (IsFinished) return;
            ResetBusy();
            ShowError("Загрузка отменена. Можно попробовать снова.");
            _services.Ui.ShowToast("Загрузка отменена", _project.Title, ToastKind.Info);
        }
        catch (Exception ex)
        {
            if (IsFinished) return;
            ResetBusy();
            ShowError("Не удалось установить файл: " + Fmt.WithoutCodes(ex.Message));
            _services.Ui.ShowToast("Не удалось установить", Fmt.WithoutCodes(ex.Message), ToastKind.Error);
        }
    }

    private async Task InstallModpackAsync(ModrinthVersionFile file)
    {
        if (_services.Downloads.ActiveJob is { IsRunning: true })
        {
            _services.Ui.ShowToast("Идёт загрузка", "Дождитесь завершения текущей задачи или отмените её внизу окна.", ToastKind.Warning);
            return;
        }

        _busy = true;
        InstallButton.IsEnabled = false;
        CancelButton.Content = "Отменить загрузку";
        ProgressPanel.Visibility = Visibility.Visible;
        ProgressPhaseText.Text = "Скачиваем модпак…";
        ProgressPercentText.Text = string.Empty;
        DownloadProgress.IsIndeterminate = true;
        DownloadProgress.Value = 0;
        InstallButtonText.Text = "Скачиваем…";
        ErrorPanel.Visibility = Visibility.Collapsed;

        var job = new DownloadJob
        {
            Title = "Установка модпака",
            Subtitle = _project.Title,
            Icon = DownloadIcon.Pack
        };

        try
        {
            GameInstance? created = null;
            await _services.Downloads.RunAsync(job, async ctx =>
            {
                created = await _services.Modpacks.InstallAsync(_project, file, ctx);
            });

            _busy = false;
            if (created is null)
            {
                ResetBusy();
                ShowError("Не удалось создать сборку из модпака.");
                return;
            }

            Result = created;
            _services.Ui.ShowToast("Модпак установлен", $"{_project.Title} · сборка «{created.Name}»", ToastKind.Success);
            Finish(true);
        }
        catch (OperationCanceledException)
        {
            if (IsFinished) return;
            ResetBusy();
            ShowError("Установка отменена. Можно попробовать снова.");
            _services.Ui.ShowToast("Установка отменена", _project.Title, ToastKind.Info);
        }
        catch (Exception ex)
        {
            if (IsFinished) return;
            ResetBusy();
            ShowError("Не удалось установить модпак: " + Fmt.WithoutCodes(ex.Message));
            _services.Ui.ShowToast("Не удалось установить модпак", Fmt.WithoutCodes(ex.Message), ToastKind.Error);
        }
    }

    private void ResetBusy()
    {
        _busy = false;
        InstallButton.IsEnabled = _file is not null;
        TargetCombo.IsEnabled = true;
        CancelButton.Content = "Отмена";
        ProgressPanel.Visibility = Visibility.Collapsed;
        InstallButtonText.Text = _file is null
            ? "Скачать"
            : _kind == CatalogKind.Modpack
                ? $"Создать сборку · {_file.SizeText}"
                : _existingInTarget is not null
                    ? $"Переустановить · {_file.SizeText}"
                    : $"Скачать · {_file.SizeText}";
    }

    private void Downloads_Updated(object? sender, EventArgs e)
    {
        if (!_busy) return;
        var job = _services.Downloads.ActiveJob;
        if (job is null || !job.Title.StartsWith("Установка", StringComparison.Ordinal)) return;

        ProgressPanel.Visibility = Visibility.Visible;
        ProgressPhaseText.Text = string.IsNullOrWhiteSpace(job.Phase) ? "Скачиваем файл…" : job.Phase;
        ProgressPercentText.Text = job.IsIndeterminate ? string.Empty : job.PercentText;
        DownloadProgress.IsIndeterminate = job.IsIndeterminate;
        DownloadProgress.Value = job.ProgressValue;
        InstallButtonText.Text = job.IsIndeterminate
            ? "Подготавливаем…"
            : $"{job.PercentText} · {job.SizeText}";
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorPanel.Visibility = Visibility.Visible;
    }

    private void OpenProject_Click(object sender, RoutedEventArgs e) => UIService.OpenUrl(_project.ProjectUrl);

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            _services.Downloads.CancelActive();
            ProgressPhaseText.Text = "Отменяем загрузку…";
            return;
        }
        Finish(false);
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) _services.Downloads.CancelActive();
        Finish(false);
    }
}
