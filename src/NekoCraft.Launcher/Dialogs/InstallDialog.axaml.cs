using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using NekoCraft.Launcher.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Dialogs;

public partial class InstallDialog : DialogWindow
{
    private sealed record DepItem(string Title, string StatusText);
    private sealed record CompatItem(string Title, string Url);

    private readonly AppServices _services;
    private readonly ModrinthProject _project;
    private readonly CatalogKind _kind;
    private readonly CatalogSource _source;
    private readonly bool _isModpack;
    private readonly GameInstance _dummy = new() { MinecraftVersion = string.Empty, Loader = LoaderKind.Vanilla };
    private readonly List<GameInstance> _targets;

    private CancellationTokenSource? _loadCts;
    private int _loadId;
    private ModrinthVersionFile? _file;
    private List<ResolvedDependency> _deps = new();
    private Task<List<ResolvedDependency>>? _depsTask;
    private string? _depsError;
    private bool _ready;
    private bool _busy;
    private bool _hasExisting;

    public GameInstance? Result { get; private set; }

    public InstallDialog() : this(App.Services, new ModrinthProject { Title = "Demo", ProjectId = "demo" }, CatalogKind.Mod, CatalogSource.Modrinth) { }

    public InstallDialog(AppServices services, ModrinthProject project, CatalogKind kind, CatalogSource source)
    {
        _services = services;
        _project = project;
        _kind = kind;
        _source = source;
        _isModpack = kind == CatalogKind.Modpack;
        _targets = services.Instances.Instances.ToList();
        InitializeComponent();
        Closed += (_, _) =>
        {
            try { _loadCts?.Cancel(); } catch { /* ignored */ }
            if (_busy) _services.Downloads.CancelActive();
        };
    }

    public static async Task<GameInstance?> ShowAsync(Window owner, AppServices services, ModrinthProject project, CatalogKind kind, CatalogSource source)
    {
        var dialog = new InstallDialog(services, project, kind, source) { Title = project.Title };
        await dialog.ShowDialog(owner);
        return dialog.Result;
    }

    private GameInstance? CurrentTarget => _isModpack ? _dummy : TargetCombo.SelectedItem as GameInstance;

    private async void Window_Opened(object? sender, EventArgs e)
    {
        ProjectTitleText.Text = _project.Title;
        ProjectAuthorText.Text = string.IsNullOrWhiteSpace(_project.Author) ? "Автор не указан" : _project.Author;
        ProjectDescText.Text = _project.Description;
        IconFallback.Text = _project.Initial;
        SourceBadge.Text = _source.Title();
        KindBadge.Text = _kind.TitleCase();
        InstallButton.Content = _isModpack ? "Создать сборку" : "Установить";

        if (_isModpack)
        {
            TargetRow.IsVisible = false;
            TargetHint.Text = string.Empty;
        }
        else
        {
            TargetCombo.ItemsSource = _targets;
            TargetCombo.SelectedItem = _services.Instances.Selected ?? _targets.FirstOrDefault();
            TargetHint.Text = _targets.Count == 0
                ? "Сборок пока нет. Создайте сборку в разделе «Сборки», затем вернитесь к установке."
                : "Можно выбрать любую сборку. Для модов подходят только Forge, NeoForge и Fabric.";
        }
        _ready = true;

        if (!string.IsNullOrWhiteSpace(_project.IconUrl))
        {
            try { IconImage.Source = await _services.Images.GetAsync(_project.IconUrl!, 128); }
            catch { /* иконка не критична */ }
        }
        await LoadFileAsync();
    }

    private async void Target_Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _busy) return;
        await LoadFileAsync();
    }

    private void SetError(string? message)
    {
        ErrorBox.IsVisible = !string.IsNullOrWhiteSpace(message);
        ErrorText.Text = message ?? string.Empty;
    }

    private async Task LoadFileAsync()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;
        var id = ++_loadId;
        _file = null;
        _deps = new List<ResolvedDependency>();
        _depsTask = null;
        _depsError = null;
        _hasExisting = false;
        FileInfo.IsVisible = false;
        FileLoadingText.IsVisible = true;
        FileLoadingText.Text = "Подбираем подходящую версию…";
        DepsSection.IsVisible = false;
        CompatSection.IsVisible = false;
        DepsList.ItemsSource = null;
        CompatList.ItemsSource = null;
        SetError(null);
        InstallButton.IsEnabled = false;

        var target = CurrentTarget;
        if (target is null)
        {
            FileLoadingText.Text = "Сначала создайте сборку — установить будет некуда.";
            return;
        }
        if (!_isModpack && _kind == CatalogKind.Mod && !target.Loader.SupportsMods())
        {
            FileLoadingText.Text = $"Сборка «{target.Name}» использует {target.Loader.Display()}: моды в неё не устанавливаются. Выберите Forge, NeoForge или Fabric-сборку.";
            return;
        }

        try
        {
            ModrinthVersionFile file;
            if (_source == CatalogSource.CurseForge && int.TryParse(_project.ProjectId, out var cfId))
                file = await _services.CurseForge.GetBestFileAsync(cfId, target, _kind, ct);
            else
                file = await _services.Modrinth.GetBestFileAsync(_project.ProjectId, target, _kind, ct);
            if (id != _loadId || ct.IsCancellationRequested) return;

            _file = file;
            FileLoadingText.IsVisible = false;
            FileInfo.IsVisible = true;
            FileNameText.Text = file.FileName;
            var type = file.VersionType switch { "beta" => "Бета", "alpha" => "Альфа", _ => "Релиз" };
            FileMetaText.Text = $"{file.VersionNumber} · {type} · {file.SizeText}" +
                                (file.RequiredDependencies > 0 ? $" · зависимостей: {file.RequiredDependencies}" : string.Empty);

            if (_isModpack)
            {
                FileStatusText.Text = "Модпак будет установлен как новая сборка — существующие сборки не изменятся.";
                FileStatusText.Foreground = (IBrush?)Application.Current?.FindResource("TextSecondaryBrush") ?? Brushes.LightGray;
            }
            else
            {
                var existing = ModrinthService.FindExistingCopy(target, _kind, file.FileName);
                _hasExisting = existing is not null;
                var others = _services.Instances.Instances.Count(i => !ReferenceEquals(i, target) && ModrinthService.FindExistingCopy(i, _kind, file.FileName) is not null);
                if (_hasExisting)
                {
                    FileStatusText.Text = "Уже установлено в этой сборке — можно переустановить." + (others > 0 ? $" Есть ещё в {others} сборк." : string.Empty);
                    FileStatusText.Foreground = (IBrush?)Application.Current?.FindResource("AmberBrush") ?? Brushes.Gold;
                    InstallButton.Content = "Переустановить";
                }
                else
                {
                    FileStatusText.Text = others > 0 ? $"Будет установлено в «{target.Name}». Уже есть в других сборках: {others}." : $"Будет установлено в «{target.Name}».";
                    FileStatusText.Foreground = (IBrush?)Application.Current?.FindResource("TextSecondaryBrush") ?? Brushes.LightGray;
                    InstallButton.Content = "Установить";
                }
            }

            InstallButton.IsEnabled = true;

            if (_kind == CatalogKind.Mod)
            {
                _depsTask = _source == CatalogSource.CurseForge
                    ? _services.CurseForge.ResolveDependenciesAsync(file, target, ct)
                    : _services.Modrinth.ResolveDependenciesAsync(file, target, ct);
            }
            _ = LoadExtrasAsync(target, id, ct);
        }
        catch (OperationCanceledException) { }
        catch (NoCompatibleVersionException ex)
        {
            if (id != _loadId) return;
            FileLoadingText.Text = ex.Message;
        }
        catch (Exception ex)
        {
            if (id != _loadId) return;
            FileLoadingText.Text = "Не удалось подобрать файл: " + ex.Message;
        }
    }

    private async Task LoadExtrasAsync(GameInstance target, int id, CancellationToken ct)
    {
        // Зависимости
        if (_depsTask is not null)
        {
            try
            {
                var deps = await _depsTask;
                if (id != _loadId) return;
                _deps = deps;
                _depsError = null;
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                if (id != _loadId) return;
                _deps = new List<ResolvedDependency>();
                _depsError = ex.Message;
            }
            if (id != _loadId) return;
            Dispatcher.UIThread.Post(() =>
            {
                if (id != _loadId) return;
                if (_depsError is not null)
                {
                    DepsSection.IsVisible = true;
                    DepsList.ItemsSource = new[] { new DepItem("Не удалось загрузить зависимости", _depsError) };
                }
                else if (_deps.Count > 0)
                {
                    DepsSection.IsVisible = true;
                    DepsList.ItemsSource = _deps.Select(d => new DepItem(d.Title, d.StatusText)).ToList();
                }
            });
        }

        // Совместимые дополнения
        try
        {
            var compat = await _services.Modrinth.GetCompatibleAsync(
                _kind, target, _source == CatalogSource.Modrinth ? _project.ProjectId : null, 4, ct);
            if (id != _loadId || ct.IsCancellationRequested) return;
            if (compat.Count > 0)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (id != _loadId) return;
                    CompatSection.IsVisible = true;
                    CompatList.ItemsSource = compat.Select(p => new CompatItem(p.Title, p.ProjectUrl)).ToList();
                });
            }
        }
        catch { /* рекомендации не критичны */ }
    }

    private void Compat_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string url }) UIService.OpenUrl(url);
    }

    private async void Install_Click(object? sender, RoutedEventArgs e)
    {
        if (_busy || _file is null) return;
        var file = _file;
        var target = CurrentTarget;
        if (target is null) return;

        if (!_isModpack && _hasExisting)
        {
            var ok = await _services.Ui.ConfirmAsync(
                "Уже установлено в этой сборке",
                $"«{target.Name}» уже содержит {_kind.Accusative()} {file.FileName}. Переустановить файл?",
                "Переустановить", danger: false);
            if (!ok) return;
        }

        _busy = true;
        SetError(null);
        InstallButton.IsEnabled = false;
        CancelButton.Content = "Отменить загрузку";
        TargetCombo.IsEnabled = false;
        FileLoadingText.IsVisible = true;
        FileLoadingText.Text = "Загрузка…";

        try
        {
            if (_isModpack)
            {
                var job = new DownloadJob { Title = "Установка модпака", Subtitle = _project.Title, Icon = DownloadIcon.Pack };
                GameInstance? created = null;
                await _services.Downloads.RunAsync(job, async ctx =>
                {
                    ctx.SetPhase("Установка модпака…");
                    created = await _services.Modpacks.InstallAsync(_project, file, ctx);
                });
                created ??= _services.Instances.Selected;
                Result = created;
                if (created is not null)
                    _services.Ui.ShowToast("Модпак установлен", $"{created.Name} · {created.FullVersionText}", ToastKind.Success);
                else
                    _services.Ui.ShowToast("Модпак установлен", _project.Title, ToastKind.Success);
                Close();
                return;
            }

            // Дожидаемся списка зависимостей, если он ещё грузится.
            if (_depsTask is not null)
            {
                try { _deps = await _depsTask; }
                catch { _deps = new List<ResolvedDependency>(); }
            }
            var depFiles = _deps.Where(d => d.NeedsDownload && d.File is not null).ToList();
            var destination = ModrinthService.InstallPath(target, _kind, file.FileName);
            var job2 = new DownloadJob
            {
                Title = $"Установка: {_kind.TitleCase()}",
                Subtitle = _project.Title,
                Icon = DownloadIcon.Mod
            };
            await _services.Downloads.RunAsync(job2, async ctx =>
            {
                if (File.Exists(destination))
                {
                    try { File.Delete(destination); } catch { /* перезапишем */ }
                }
                ctx.SetPhase("Скачиваем " + _kind.Accusative() + "…");
                ctx.SetTotal(file.Size + depFiles.Sum(d => d.File!.Size));
                await ctx.DownloadFileAsync(file.Url, destination, file.Size, file.Sha1);
                foreach (var dep in depFiles)
                {
                    var depDest = ModrinthService.InstallPath(target, CatalogKind.Mod, dep.File!.FileName);
                    await ctx.DownloadFileAsync(dep.File.Url, depDest, dep.File.Size, dep.File.Sha1);
                }
            });

            Result = target;
            try { await _services.Instances.RefreshStatsAsync(target); } catch { /* ignored */ }
            var installedDeps = depFiles.Count;
            var missing = _deps.Count(d => d.File is null);
            var suffix = missing > 0 ? $" · не найдено: {missing}" : string.Empty;
            _services.Ui.ShowToast("Установлено", $"{_project.Title} · {target.Name} · зависимостей: {installedDeps}{suffix}", ToastKind.Success);
            Close();
        }
        catch (OperationCanceledException)
        {
            _busy = false;
            TargetCombo.IsEnabled = true;
            CancelButton.Content = "Закрыть";
            InstallButton.IsEnabled = _file is not null;
            FileLoadingText.IsVisible = false;
            FileInfo.IsVisible = _file is not null;
            SetError("Загрузка отменена. Можно попробовать снова.");
        }
        catch (Exception ex)
        {
            _busy = false;
            TargetCombo.IsEnabled = true;
            CancelButton.Content = "Закрыть";
            InstallButton.IsEnabled = _file is not null;
            FileLoadingText.IsVisible = false;
            FileInfo.IsVisible = _file is not null;
            SetError("Не удалось установить: " + ex.Message);
        }
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e)
    {
        if (_busy)
        {
            _services.Downloads.CancelActive();
            return;
        }
        try { _loadCts?.Cancel(); } catch { /* ignored */ }
        Close();
    }
}
