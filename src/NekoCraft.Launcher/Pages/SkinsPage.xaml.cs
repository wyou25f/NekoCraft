using System.Windows;
using System.Windows.Controls;
using NekoCraft.Launcher.Dialogs;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Pages;

public partial class SkinsPage : UserControl
{
    private readonly AppServices _services;
    private SkinCatalog? _catalog;
    private bool _showCapes;
    private bool _applying;
    private bool _publishing;
    private bool _loaded;
    private bool _hooked;
    private string _loadedSource = string.Empty;
    private CancellationTokenSource? _loadCts;

    public SkinsPage(AppServices services)
    {
        _services = services;
        InitializeComponent();
        SkinsTab.IsChecked = true;
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        RefreshShell();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        Hook();
        RefreshShell();
        if (!_loaded || !string.Equals(_loadedSource, _services.SkinCatalog.BaseUrl, StringComparison.OrdinalIgnoreCase))
            await ReloadAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Unhook();
        _loadCts?.Cancel();
    }

    private void Hook()
    {
        if (_hooked) return;
        _hooked = true;
        _services.Settings.Changed += OnExternalChanged;
        _services.GitHub.SessionChanged += OnExternalChanged;
        _services.Accounts.Changed += OnExternalChanged;
    }

    private void Unhook()
    {
        if (!_hooked) return;
        _hooked = false;
        _services.Settings.Changed -= OnExternalChanged;
        _services.GitHub.SessionChanged -= OnExternalChanged;
        _services.Accounts.Changed -= OnExternalChanged;
    }

    private void OnExternalChanged(object? sender, EventArgs e)
    {
        _services.Ui.Post(() =>
        {
            RefreshShell();
            if (!string.Equals(_loadedSource, _services.SkinCatalog.BaseUrl, StringComparison.OrdinalIgnoreCase))
                _ = ReloadAsync();
        });
    }

    private void RefreshShell()
    {
        var configured = _services.SkinCatalog.IsConfigured;
        SetupCard.Visibility = configured ? Visibility.Collapsed : Visibility.Visible;
        ReloadButton.IsEnabled = configured;
        OpenSiteButton.IsEnabled = configured;

        var session = _services.GitHub.Session;
        if (session is not null)
        {
            GitHubInitial.Text = string.IsNullOrWhiteSpace(session.Login) ? "G" : session.Login[..1].ToUpperInvariant();
            GitHubStatusText.Text = $"GitHub: @{session.Login}";
            var skinNeko = _services.SkinCatalog.IsSkinNeko;
            var repo = skinNeko ? _services.SkinCatalog.SkinNekoRepo : _services.Settings.Current.GitHubRepo;
            var branchNote = skinNeko ? $" · ветка {_services.SkinCatalog.BranchLabel}" : string.Empty;
            var player = _services.Accounts.Active?.Name;
            var playerNote = skinNeko && !string.IsNullOrWhiteSpace(player) ? $" Профиль CustomSkinLoader: {player}." : string.Empty;
            GitHubHint.Text = string.IsNullOrWhiteSpace(repo)
                ? "Вход выполнен, но в настройках не указан GitHub-репозиторий каталога (владелец/репозиторий)."
                : $"Публикация идёт Pull Request'ом в {repo}{branchNote}. Автор указывается как @{session.Login}.{playerNote}";
            GitHubLoginButton.Visibility = Visibility.Collapsed;
            GitHubLogoutButton.Visibility = Visibility.Visible;
        }
        else
        {
            GitHubInitial.Text = "G";
            GitHubStatusText.Text = "GitHub не подключён";
            GitHubHint.Text = "Войдите через GitHub, чтобы публиковать свои скины и плащи в каталог Pull Request'ом.";
            GitHubLoginButton.Visibility = Visibility.Visible;
            GitHubLogoutButton.Visibility = Visibility.Collapsed;
        }

        var canPublish = session is not null && !_publishing;
        PublishButton.IsEnabled = canPublish;
        PublishButtonText.Text = _publishing
            ? "Публикация…"
            : _showCapes ? "Опубликовать свой плащ" : "Опубликовать свой скин";
        PublishButton.ToolTip = session is null
            ? "Сначала войдите через GitHub — публикация создаёт Pull Request в репозитории каталога."
            : null;
        OpenSiteButton.Visibility = configured ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (SkinsList is null || CapesList is null) return;
        _showCapes = ReferenceEquals(sender, CapesTab);
        SkinsList.Visibility = _showCapes ? Visibility.Collapsed : Visibility.Visible;
        CapesList.Visibility = _showCapes ? Visibility.Visible : Visibility.Collapsed;
        UpdateCounts();
        if (_catalog is not null) UpdateContentState();
        if (PublishButtonText is not null)
            PublishButtonText.Text = _showCapes ? "Опубликовать свой плащ" : "Опубликовать свой скин";
    }

    private async Task ReloadAsync()
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        var cts = new CancellationTokenSource();
        _loadCts = cts;
        var ct = cts.Token;
        _loaded = true;
        _loadedSource = _services.SkinCatalog.BaseUrl;

        if (!_services.SkinCatalog.IsConfigured)
        {
            _catalog = null;
            SkinsList.ItemsSource = null;
            CapesList.ItemsSource = null;
            CatalogCountText.Text = string.Empty;
            CacheNoteText.Text = string.Empty;
            LoadingPanel.Visibility = Visibility.Collapsed;
            EmptyPanel.Visibility = Visibility.Collapsed;
            ErrorPanel.Visibility = Visibility.Collapsed;
            ContentScroll.Visibility = Visibility.Collapsed;
            RefreshShell();
            return;
        }

        ContentScroll.Visibility = Visibility.Collapsed;
        EmptyPanel.Visibility = Visibility.Collapsed;
        ErrorPanel.Visibility = Visibility.Collapsed;
        LoadingText.Text = "Загружаем каталог…";
        LoadingPanel.Visibility = Visibility.Visible;

        try
        {
            var catalog = await _services.SkinCatalog.LoadAsync(ct);
            if (!ReferenceEquals(_loadCts, cts)) return;
            _catalog = catalog;
            SkinsList.ItemsSource = catalog.Skins;
            CapesList.ItemsSource = catalog.Capes;
            CacheNoteText.Text = _services.SkinCatalog.LoadedFromCache ? "сеть недоступна · показан сохранённый каталог" : string.Empty;
            UpdateCounts();
            LoadingPanel.Visibility = Visibility.Collapsed;
            UpdateContentState();
            _ = FillPreviewsAsync(catalog, cts);
        }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(_loadCts, cts))
            {
                LoadingPanel.Visibility = Visibility.Collapsed;
            }
        }
        catch (Exception ex)
        {
            if (!ReferenceEquals(_loadCts, cts)) return;
            LoadingPanel.Visibility = Visibility.Collapsed;
            ContentScroll.Visibility = Visibility.Collapsed;
            EmptyPanel.Visibility = Visibility.Collapsed;
            ErrorText.Text = Fmt.WithoutCodes(ex.Message);
            ErrorPanel.Visibility = Visibility.Visible;
        }
    }

    private async Task FillPreviewsAsync(SkinCatalog catalog, CancellationTokenSource cts)
    {
        try
        {
            await _services.SkinCatalog.FillPreviewsAsync(catalog, cts.Token);
        }
        catch (OperationCanceledException) { /* страница закрыта */ }
        catch { /* превью не критичны */ }
    }

    private void UpdateCounts()
    {
        var catalog = _catalog;
        if (catalog is null)
        {
            CatalogCountText.Text = string.Empty;
            return;
        }
        var count = _showCapes ? catalog.Capes.Count : catalog.Skins.Count;
        var noun = _showCapes
            ? (count % 10 == 1 && count % 100 != 11 ? "плащ" : "плащей")
            : (count % 10 == 1 && count % 100 != 11 ? "скин" : "скинов");
        var host = Uri.TryCreate(_services.SkinCatalog.BaseUrl, UriKind.Absolute, out var uri) ? uri.Host : string.Empty;
        CatalogCountText.Text = _services.SkinCatalog.IsSkinNeko
            ? $"{count} {noun} · SkinNeko · {_services.SkinCatalog.BranchLabel}"
            : string.IsNullOrWhiteSpace(host) ? $"{count} {noun}" : $"{count} {noun} · {host}";
    }

    private void UpdateContentState()
    {
        var catalog = _catalog;
        if (catalog is null) return;
        var count = _showCapes ? catalog.Capes.Count : catalog.Skins.Count;
        if (count == 0)
        {
            ContentScroll.Visibility = Visibility.Collapsed;
            ErrorPanel.Visibility = Visibility.Collapsed;
            EmptyTitleText.Text = _showCapes ? "В каталоге пока нет плащей" : "В каталоге пока нет скинов";
            EmptyHintText.Text = "Нажмите «Опубликовать свой…» — лаунчер создаст Pull Request с вашим файлом и записью в catalog.json.";
            EmptyPanel.Visibility = Visibility.Visible;
        }
        else
        {
            EmptyPanel.Visibility = Visibility.Collapsed;
            ErrorPanel.Visibility = Visibility.Collapsed;
            ContentScroll.Visibility = Visibility.Visible;
        }
    }

    private async void Reload_Click(object sender, RoutedEventArgs e) => await ReloadAsync();

    private void OpenSettings_Click(object sender, RoutedEventArgs e) => _services.Ui.Navigate("settings");

    private void OpenSite_Click(object sender, RoutedEventArgs e)
    {
        if (!_services.SkinCatalog.IsConfigured) return;
        UIService.OpenUrl(_services.SkinCatalog.SiteUrl);
    }

    private async void ApplySkin_Click(object sender, RoutedEventArgs e)
    {
        if (_applying) return;
        if ((sender as FrameworkElement)?.Tag is not SkinCatalogSkin entry) return;

        var state = _services.Profile.State;
        var activeIndex = _services.Profile.ActiveSlotIndex;
        var target = activeIndex;
        if (!_services.Profile.Slot(activeIndex).HasSkin)
        {
            target = activeIndex;
        }
        else if (!_services.Profile.Slot(1 - activeIndex).HasSkin)
        {
            target = 1 - activeIndex;
        }
        else
        {
            var ok = await _services.Ui.ConfirmAsync(
                "Заменить скин?",
                $"Слот {activeIndex + 1} уже занят. Заменить его на «{entry.Name}» из каталога?",
                "Заменить", danger: false);
            if (!ok) return;
            target = activeIndex;
        }

        _applying = true;
        try
        {
            await _services.SkinCatalog.ApplySkinAsync(entry, target);
            _services.Ui.ShowToast("Скин применён", $"«{entry.Name}» · слот {target + 1}", ToastKind.Success);
        }
        catch (SkinException ex)
        {
            _services.Ui.ShowToast("Не удалось применить скин", Fmt.WithoutCodes(ex.Message), ToastKind.Error);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось применить скин", Fmt.WithoutCodes(ex.Message), ToastKind.Error);
        }
        finally
        {
            _applying = false;
        }
    }

    private async void ApplyCape_Click(object sender, RoutedEventArgs e)
    {
        if (_applying) return;
        if ((sender as FrameworkElement)?.Tag is not SkinCatalogCape entry) return;

        if (_services.Profile.State.HasCape)
        {
            var ok = await _services.Ui.ConfirmAsync(
                "Заменить плащ?",
                $"Сейчас выбран «{_services.Profile.State.CapeName}». Заменить его на «{entry.Name}» из каталога?",
                "Заменить", danger: false);
            if (!ok) return;
        }

        _applying = true;
        try
        {
            await _services.SkinCatalog.ApplyCapeAsync(entry);
            _services.Ui.ShowToast("Плащ надет", $"«{entry.Name}» · виден в лаунчере", ToastKind.Success);
        }
        catch (SkinException ex)
        {
            _services.Ui.ShowToast("Не удалось надеть плащ", Fmt.WithoutCodes(ex.Message), ToastKind.Error);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось надеть плащ", Fmt.WithoutCodes(ex.Message), ToastKind.Error);
        }
        finally
        {
            _applying = false;
        }
    }

    private async void Publish_Click(object sender, RoutedEventArgs e)
    {
        if (_publishing) return;
        var session = _services.GitHub.Session;
        if (session is null)
        {
            _services.Ui.ShowToast("Нужен GitHub", "Войдите через GitHub, чтобы публиковать скины и плащи.", ToastKind.Warning);
            return;
        }
        if (!_services.SkinCatalog.IsConfigured)
        {
            _services.Ui.ShowToast("Источник не настроен", "Сначала укажите URL каталога и репозиторий в настройках.", ToastKind.Warning);
            return;
        }

        byte[] bytes;
        if (_showCapes)
        {
            var path = _services.Profile.State.CapePath;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                _services.Ui.ShowToast("Нет плаща", "Сначала выберите или импортируйте плащ в профиле.", ToastKind.Warning);
                return;
            }
            bytes = await File.ReadAllBytesAsync(path);
        }
        else
        {
            var slot = _services.Profile.ActiveSlot;
            if (slot is null || !slot.HasSkin || string.IsNullOrWhiteSpace(slot.FilePath))
            {
                _services.Ui.ShowToast("Нет скина", "Сначала выберите или импортируйте скин в профиле.", ToastKind.Warning);
                return;
            }
            bytes = await File.ReadAllBytesAsync(slot.FilePath);
        }

        var initialName = _showCapes ? _services.Profile.State.CapeName : _services.Profile.ActiveSlot?.DisplayName ?? string.Empty;
        var prompt = new PromptDialog(
            _showCapes ? "Публикация плаща" : "Публикация скина",
            _showCapes ? "Название плаща в каталоге" : "Название скина в каталоге",
            _services.SkinCatalog.IsSkinNeko
                ? $"Лаунчер добавит файл, запись в catalog.json и профиль CustomSkinLoader для «{_services.Accounts.Active?.Name}», а затем откроет Pull Request в ветку {_services.SkinCatalog.Branch} (SkinNeko). После принятия работа появится в каталоге."
                : "Лаунчер создаст ветку в вашем форке, добавит файл и запись в catalog.json, а затем откроет Pull Request. После принятия работа появится в каталоге.",
            initialName ?? string.Empty,
            okText: "Опубликовать",
            placeholder: _showCapes ? "Например, Neko Cape" : "Например, Neko Classic",
            maxLength: 40,
            label: "НАЗВАНИЕ");
        _services.Ui.ShowDialog(prompt, 520);
        await Task.Yield();
        if (!prompt.IsFinished) return;
        var name = prompt.Value.Trim();

        _publishing = true;
        RefreshShell();
        try
        {
            void Status(string text)
            {
                _services.Ui.Post(() =>
                {
                    if (PublishButtonText is not null) PublishButtonText.Text = "Публикация…";
                    GitHubHint.Text = text;
                    GitHubStatusText.Text = "Публикуем в GitHub…";
                });
            }

            string prUrl;
            if (_showCapes)
            {
                prUrl = await _services.SkinCatalog.PublishCapeAsync(bytes, name, Array.Empty<string>(), Status);
            }
            else
            {
                var model = _services.Profile.ActiveSlot?.IsSlim == true ? "slim" : "classic";
                prUrl = await _services.SkinCatalog.PublishSkinAsync(bytes, name, model, Array.Empty<string>(), Status);
            }

            _services.Ui.ShowToast(
                "Pull Request создан",
                "После принятия работа появится в каталоге. Открываем PR в браузере…",
                ToastKind.Success);
            UIService.OpenUrl(prUrl);
        }
        catch (GitHubException ex)
        {
            _services.Ui.ShowToast("Не удалось опубликовать", Fmt.WithoutCodes(ex.Message), ToastKind.Error);
        }
        catch (OperationCanceledException)
        {
            _services.Ui.ShowToast("Публикация отменена", "Действие прервано.", ToastKind.Warning);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось опубликовать", Fmt.WithoutCodes(ex.Message), ToastKind.Error);
        }
        finally
        {
            _publishing = false;
            RefreshShell();
        }
    }

    private async void GitHubLogin_Click(object sender, RoutedEventArgs e)
    {
        var clientId = _services.GitHub.ClientId;
        if (string.IsNullOrWhiteSpace(clientId))
        {
            _services.Ui.ShowToast("Нужен GitHub Client ID", "Добавьте Client ID OAuth App (с включённым Device Flow) в настройках.", ToastKind.Warning);
            _services.Ui.Navigate("settings");
            return;
        }

        try
        {
            var code = await _services.GitHub.StartDeviceCodeAsync();
            var dialog = new DeviceCodeDialog(
                "Вход через GitHub",
                "Откройте страницу GitHub, введите код и подтвердите доступ. Окно закроется само, когда вход завершится.",
                code.UserCode,
                code.VerificationUri,
                "Код готов. Ожидаем подтверждение на GitHub…",
                isGitHub: true);
            _services.Ui.ShowDialog(dialog, 540);
            _ = PollGitHubAsync(dialog, code, clientId);
        }
        catch (GitHubException ex)
        {
            _services.Ui.ShowToast("Не удалось начать вход", Fmt.WithoutCodes(ex.Message), ToastKind.Error);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось начать вход", Fmt.WithoutCodes(ex.Message), ToastKind.Error);
        }
    }

    private async Task PollGitHubAsync(DeviceCodeDialog dialog, GitHubDeviceCode code, string clientId)
    {
        try
        {
            var session = await _services.GitHub.PollAsync(code, clientId, dialog.SetStatus, dialog.Token);
            dialog.CompleteSuccess($"Готово: вход выполнен как @{session.Login}");
            _services.Ui.ShowToast("GitHub подключён", $"Вы вошли как @{session.Login}", ToastKind.Success);
            _services.Ui.Post(RefreshShell);
        }
        catch (OperationCanceledException)
        {
            // пользователь закрыл окно — ничего не показываем
        }
        catch (Exception ex)
        {
            dialog.SetError(Fmt.WithoutCodes(ex.Message));
        }
        finally
        {
            dialog.DisposeToken();
        }
    }

    private async void GitHubLogout_Click(object sender, RoutedEventArgs e)
    {
        await _services.GitHub.SignOutAsync();
        _services.Ui.ShowToast("Вы вышли из GitHub", "Токен удалён с этого компьютера.", ToastKind.Info);
    }
}
