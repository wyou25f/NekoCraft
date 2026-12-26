using System.Windows;
using System.Windows.Controls;
using NekoCraft.Launcher.Dialogs;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Pages;

public partial class AccountsPage : UserControl
{
    private readonly AppServices _services;
    private string? _capesAccountId;
    private bool _capesLoading;

    public AccountsPage(AppServices services)
    {
        _services = services;
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _services.Accounts.Changed += OnAccountsChanged;
        _services.Settings.Changed += OnSettingsChanged;
        _services.NekoId.Changed += OnNekoIdChanged;
        _services.GitHub.SessionChanged += OnNekoIdChanged;
        await RefreshAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _services.Accounts.Changed -= OnAccountsChanged;
        _services.Settings.Changed -= OnSettingsChanged;
        _services.NekoId.Changed -= OnNekoIdChanged;
        _services.GitHub.SessionChanged -= OnNekoIdChanged;
    }

    private void OnNekoIdChanged(object? sender, EventArgs e)
        => Dispatcher.BeginInvoke(RefreshNekoId);

    private void OnAccountsChanged(object? sender, EventArgs e)
        => Dispatcher.BeginInvoke(() => _ = RefreshAsync());

    private void OnSettingsChanged(object? sender, EventArgs e)
        => Dispatcher.BeginInvoke(() => _ = RefreshAsync());

    private async Task RefreshAsync()
    {
        RefreshNekoId();
        var clientId = _services.Accounts.MicrosoftClientId;
        if (string.IsNullOrWhiteSpace(clientId))
        {
            MicrosoftStatusText.Text = "Client ID Microsoft не указан — вход через Microsoft выключен";
            MicrosoftStatusHint.Text = "Зарегистрируйте приложение в Microsoft Azure (публичный клиент) и вставьте его Client ID в настройках. Офлайн-аккаунты работают всегда.";
        }
        else
        {
            MicrosoftStatusText.Text = "Microsoft-вход настроен";
            MicrosoftStatusHint.Text = $"Client ID: {clientId[..Math.Min(8, clientId.Length)]}… · пароль вводится только на сайте Microsoft, лаунчер его не видит.";
        }

        var active = _services.Accounts.Active;
        AccountsList.ItemsSource = null;
        AccountsList.ItemsSource = _services.Accounts.Accounts.ToList();

        if (active is { IsMicrosoft: true })
        {
            CapesCard.Visibility = Visibility.Visible;
            if (!string.Equals(_capesAccountId, active.Id, StringComparison.Ordinal))
            {
                _capesAccountId = active.Id;
                await LoadCapesAsync();
            }
        }
        else
        {
            CapesCard.Visibility = Visibility.Collapsed;
            _capesAccountId = null;
            CapesList.ItemsSource = null;
        }
    }

    private async Task LoadCapesAsync()
    {
        if (_capesLoading) return;
        var account = _services.Accounts.Active;
        if (account is not { IsMicrosoft: true })
        {
            CapesList.ItemsSource = null;
            return;
        }
        _capesLoading = true;
        CapesStatusText.Text = "Загружаем плащи из Minecraft API…";
        try
        {
            var profile = await _services.Accounts.GetMicrosoftProfileAsync(account);
            CapesList.ItemsSource = profile.Capes
                .OrderByDescending(c => c.IsActive)
                .ToList();
            CapesStatusText.Text = profile.Capes.Count == 0
                ? "У этого аккаунта нет официальных плащей. Плащи из каталога лаунчера можно примерить локально на странице профиля."
                : $"Найдено плащей: {profile.Capes.Count} · {profile.Name}";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            CapesList.ItemsSource = null;
            CapesStatusText.Text = ex.Message + " Если сессия истекла, войдите через Microsoft заново.";
        }
        finally
        {
            _capesLoading = false;
        }
    }

    private void OpenSettings_Click(object sender, RoutedEventArgs e) => _services.Ui.Navigate("settings");

    private async Task<string?> PromptAsync(string title, string subtitle, string hint, string initial, string okText, Func<string, string?> validate)
    {
        var dialog = new PromptDialog(title, subtitle, hint, initial, okText,
            placeholder: "Например, NekoSteve", maxLength: 16, validate: validate);
        var tcs = new TaskCompletionSource<string?>();
        dialog.Completed += (_, ok) => tcs.TrySetResult(ok ? dialog.Value : null);
        _services.Ui.ShowDialog(dialog, 470);
        return await tcs.Task;
    }

    private async void AddOffline_Click(object sender, RoutedEventArgs e)
    {
        var value = await PromptAsync(
            "Новый офлайн-аккаунт",
            "Локальный профиль без входа. Ник и UUID попадут в Minecraft при запуске.",
            "3–16 символов: латиница, цифры и подчёркивание. Ник можно изменить позже.",
            string.Empty,
            "Создать",
            v =>
            {
                if (!ProfileService.IsValidNickname(v)) return "Ник: 3–16 символов, только латиница, цифры и подчёркивание.";
                if (_services.Accounts.Accounts.Any(a => string.Equals(a.Name, v, StringComparison.OrdinalIgnoreCase)))
                    return "Аккаунт с таким ником уже есть в списке.";
                return null;
            });
        if (value is null) return;
        try
        {
            var account = await _services.Accounts.AddOfflineAsync(value);
            _services.Ui.ShowToast("Офлайн-аккаунт добавлен", $"Теперь активен {account.Name}", ToastKind.Success);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось добавить аккаунт", ex.Message, ToastKind.Error);
        }
    }

    private async void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Account account } || account.Kind != AccountKind.Offline) return;
        var value = await PromptAsync(
            "Переименовать офлайн-аккаунт",
            $"Новый ник для «{account.Name}». UUID пересчитается вместе с ником.",
            "3–16 символов: латиница, цифры и подчёркивание.",
            account.Name,
            "Сохранить",
            v =>
            {
                if (!ProfileService.IsValidNickname(v)) return "Ник: 3–16 символов, только латиница, цифры и подчёркивание.";
                if (_services.Accounts.Accounts.Any(a => !ReferenceEquals(a, account) && string.Equals(a.Name, v, StringComparison.OrdinalIgnoreCase)))
                    return "Аккаунт с таким ником уже есть в списке.";
                return null;
            });
        if (value is null) return;
        try
        {
            await _services.Accounts.RenameOfflineAsync(account, value);
            _services.Ui.ShowToast("Аккаунт переименован", value, ToastKind.Success);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось переименовать", ex.Message, ToastKind.Error);
        }
    }

    private async void SetActive_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Account account }) return;
        try
        {
            await _services.Accounts.SetActiveAsync(account);
            _services.Ui.ShowToast("Активный аккаунт", $"{account.Name} · {account.KindText}", ToastKind.Success);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось переключить аккаунт", ex.Message, ToastKind.Error);
        }
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Account account }) return;
        var extra = account.IsMicrosoft ? " Токены входа будут удалены с компьютера." : string.Empty;
        var confirmed = await _services.Ui.ConfirmAsync(
            "Удалить аккаунт?",
            $"Аккаунт «{account.Name}» ({account.KindText}) исчезнет из лаунчера.{extra}",
            "Удалить");
        if (!confirmed) return;
        try
        {
            await _services.Accounts.RemoveAsync(account);
            _services.Ui.ShowToast("Аккаунт удалён", account.Name, ToastKind.Info);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось удалить аккаунт", ex.Message, ToastKind.Error);
        }
    }

    // ===================== NekoID: три способа входа =====================

    private void RefreshNekoId()
    {
        var active = _services.NekoId.Active;
        NekoIdSignedOutPanel.Visibility = active is null ? Visibility.Visible : Visibility.Collapsed;
        NekoIdSignedInPanel.Visibility = active is null ? Visibility.Collapsed : Visibility.Visible;
        NekoIdSignOutButton.Visibility = active is null ? Visibility.Collapsed : Visibility.Visible;
        NekoIdCard.Visibility = Visibility.Visible;

        var cloud = _services.NekoId;
        NekoIdCloudStatusText.Text = cloud.CloudStatusLabel;
        NekoIdCloudDetailText.Text = cloud.CloudMessage +
            (cloud.HasCloudToken ? $" Источник токена: {cloud.CloudTokenSource}." : string.Empty) +
            " Аккаунты NekoID из лаунчера и сайта SkinNeko общие.";

        if (active is null)
        {
            var gh = _services.GitHub.Session;
            var registered = cloud.Accounts.Count;
            NekoIdHintText.Text = gh is not null
                ? $"GitHub уже подключён как {gh.Login}: кнопка «Войти через GitHub» привяжет его к NekoID без нового кода. Для облака wyou25f/NekoID нужен доступ к приватному репозиторию (scope repo); если сессия старая — перевойдите через GitHub или укажите PAT ниже. Сохранённых NekoID: {registered}."
                : registered > 0
                    ? $"Сохранённых NekoID на компьютере: {registered}. Войдите по паролю, через GitHub или Microsoft; для облака wyou25f/NekoID подключите GitHub или PAT ниже."
                    : "NekoID хранится в облаке wyou25f/NekoID: вход по паролю, через GitHub или Microsoft. Чтобы синхронизация заработала, войдите через GitHub с доступом к приватному репозиторию или укажите PAT ниже.";
            return;
        }

        NekoIdInitialText.Text = active.Initial;
        NekoIdActiveIdText.Text = active.Id;
        NekoIdModeText.Text = $"{active.ModeText} · {active.ModeHint} · ник: {active.NickText}";
        NekoIdGitHubText.Text = active.GitHubText;
        NekoIdMicrosoftText.Text = active.MicrosoftText;
        NekoIdGitHubLinkButton.Content = active.HasGitHub ? "Отвязать GitHub" : "Привязать GitHub";
        NekoIdMicrosoftLinkButton.Content = active.HasMicrosoft ? "Отвязать Microsoft" : "Привязать Microsoft";
        NekoIdWaysText.Text = $"Способы входа: {active.MethodsText}. Ветка SkinNeko для этого NekoID: {active.BranchText}.";
    }

    private async void NekoIdSignOut_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var id = _services.NekoId.Active?.Id;
            await _services.NekoId.SignOutAsync();
            _services.Ui.ShowToast("Вы вышли из NekoID", id ?? string.Empty, ToastKind.Info);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось выйти из NekoID", ex.Message, ToastKind.Error);
        }
    }

    private async void NekoIdCloudTokenSave_Click(object sender, RoutedEventArgs e)
    {
        var token = NekoIdCloudTokenBox.Password.Trim();
        if (token.Length == 0)
        {
            _services.Ui.ShowToast("Нужен токен", "Вставьте fine-grained PAT с правом Contents: Read and write на wyou25f/NekoID.", ToastKind.Warning);
            return;
        }
        try
        {
            await _services.NekoId.SetCloudTokenAsync(token);
            NekoIdCloudTokenBox.Password = string.Empty;
            var (pulled, pushed) = await _services.NekoId.SyncAsync();
            _services.Ui.ShowToast("Облако NekoID подключено", $"Получено из wyou25f/NekoID: {pulled}, отправлено: {pushed}", ToastKind.Success);
        }
        catch (Exception ex)
        {
            NekoIdCloudTokenBox.Password = string.Empty;
            _services.Ui.ShowToast("Не удалось подключить облако NekoID", ex.Message, ToastKind.Error);
        }
    }

    private async void NekoIdCloudSync_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var (pulled, pushed) = await _services.NekoId.SyncAsync();
            _services.Ui.ShowToast("NekoID синхронизирован", $"wyou25f/NekoID · получено {pulled}, отправлено {pushed}", ToastKind.Success);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось синхронизировать NekoID", ex.Message, ToastKind.Error);
        }
    }

    private async void NekoIdCloudTokenClear_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await _services.NekoId.ClearCloudTokenAsync();
            _services.Ui.ShowToast("Токен облака удалён", "Сохранённый PAT очищен.", ToastKind.Info);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось убрать токен", ex.Message, ToastKind.Error);
        }
    }

    private async void NekoLogin_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new NekoIdDialog(startRegister: false);
        var tcs = new TaskCompletionSource<bool>();
        dialog.Completed += (_, ok) => tcs.TrySetResult(ok);
        _services.Ui.ShowDialog(dialog, 560);
        if (!await tcs.Task) return;
        try
        {
            var account = await _services.NekoId.SignInAsync(dialog.Id, dialog.Password);
            _services.Ui.ShowToast("Вход по NekoID", $"{account.Id} · {account.ModeText}", ToastKind.Success);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось войти", ex.Message, ToastKind.Error);
        }
    }

    private async void NekoRegister_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new NekoIdDialog(startRegister: true);
        var tcs = new TaskCompletionSource<bool>();
        dialog.Completed += (_, ok) => tcs.TrySetResult(ok);
        _services.Ui.ShowDialog(dialog, 560);
        if (!await tcs.Task) return;
        try
        {
            var account = await _services.NekoId.RegisterAsync(dialog.Id, dialog.Password, dialog.Mode, dialog.Nick);
            _services.Ui.ShowToast("NekoID создан", $"{account.Id} · {account.ModeText}", ToastKind.Success);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось создать NekoID", ex.Message, ToastKind.Error);
        }
    }

    private async void NekoIdNick_Click(object sender, RoutedEventArgs e)
    {
        var active = _services.NekoId.Active;
        if (active is null) return;
        var value = await PromptAsync(
            "Ник в Minecraft",
            $"Ник для NekoID «{active.Id}»: используется в каталоге скинов и профиле CustomSkinLoader.",
            "3–16 символов: латиница, цифры и подчёркивание. Можно оставить пустым.",
            active.Nick,
            "Сохранить",
            v => v.Length > 0 && !ProfileService.IsValidNickname(v) ? "Ник: 3–16 символов — латиница, цифры и подчёркивание." : null);
        if (value is null) return;
        try
        {
            await _services.NekoId.SetNickAsync(active, value);
            _services.Ui.ShowToast("Ник NekoID сохранён", value.Length == 0 ? "не указан" : value, ToastKind.Success);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось сохранить ник", ex.Message, ToastKind.Error);
        }
    }

    private async void NekoGitHub_Click(object sender, RoutedEventArgs e)
    {
        if (_services.GitHub.Session is { } session)
        {
            try
            {
                var neko = await _services.NekoId.SignInOrLinkGitHubAsync(session.Login);
                _services.Ui.ShowToast("NekoID и GitHub", $"{neko.Id} · GitHub {session.Login}", ToastKind.Success);
            }
            catch (Exception ex)
            {
                _services.Ui.ShowToast("Не удалось привязать GitHub", ex.Message, ToastKind.Error);
            }
            return;
        }
        await StartGitHubNekoFlowAsync();
    }

    private async void NekoIdGitHubLink_Click(object sender, RoutedEventArgs e)
    {
        var active = _services.NekoId.Active;
        if (active is null) return;
        if (active.HasGitHub)
        {
            var confirmed = await _services.Ui.ConfirmAsync(
                "Отвязать GitHub?",
                $"GitHub «{active.GitHubLogin}» больше не сможет входить в NekoID «{active.Id}». Сам вход в GitHub в лаунчере останется.",
                "Отвязать");
            if (!confirmed) return;
            try
            {
                await _services.NekoId.UnlinkGitHubAsync(active);
                _services.Ui.ShowToast("GitHub отвязан", active.Id, ToastKind.Info);
            }
            catch (Exception ex)
            {
                _services.Ui.ShowToast("Не удалось отвязать GitHub", ex.Message, ToastKind.Warning);
            }
            return;
        }
        if (_services.GitHub.Session is { } session)
        {
            try
            {
                await _services.NekoId.SignInOrLinkGitHubAsync(session.Login);
                _services.Ui.ShowToast("GitHub привязан", $"{session.Login} → {active.Id}", ToastKind.Success);
            }
            catch (Exception ex)
            {
                _services.Ui.ShowToast("Не удалось привязать GitHub", ex.Message, ToastKind.Error);
            }
            return;
        }
        await StartGitHubNekoFlowAsync();
    }

    private async Task StartGitHubNekoFlowAsync()
    {
        GitHubDeviceCode code;
        try
        {
            code = await _services.GitHub.StartDeviceCodeAsync();
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось начать вход через GitHub", ex.Message, ToastKind.Error);
            return;
        }

        var dialog = new DeviceCodeDialog(
            "Вход через GitHub",
            "Откройте страницу GitHub, введите код и разрешите доступ. После подтверждения GitHub-логин привяжется к NekoID.",
            code.UserCode,
            code.VerificationUri,
            "Код готов. Ожидаем подтверждение на сайте GitHub…",
            isGitHub: true);
        _services.Ui.ShowDialog(dialog, 540);
        _ = PollGitHubNekoAsync(dialog, code);
    }

    private async Task PollGitHubNekoAsync(DeviceCodeDialog dialog, GitHubDeviceCode code)
    {
        try
        {
            var session = await _services.GitHub.PollAsync(code, _services.GitHub.ClientId, text => dialog.SetStatus(text), dialog.Token);
            var neko = await _services.NekoId.SignInOrLinkGitHubAsync(session.Login);
            dialog.CompleteSuccess($"GitHub: {session.Login} · NekoID: {neko.Id}");
            _services.Ui.ShowToast("NekoID и GitHub", $"{neko.Id} · GitHub {session.Login} привязан", ToastKind.Success);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            dialog.SetError(ex.Message);
        }
    }

    private async void NekoMicrosoft_Click(object sender, RoutedEventArgs e)
    {
        // Если Microsoft-аккаунт уже добавлен в лаунчер — просто привязываем его к NekoID.
        if (_services.Accounts.Active is { IsMicrosoft: true } existing)
        {
            try
            {
                var neko = await _services.NekoId.SignInOrLinkMicrosoftAsync(existing);
                _services.Ui.ShowToast("NekoID и Microsoft", $"{neko.Id} · Microsoft {existing.Name}", ToastKind.Success);
            }
            catch (Exception ex)
            {
                _services.Ui.ShowToast("Не удалось привязать Microsoft", ex.Message, ToastKind.Error);
            }
            return;
        }
        await BeginMicrosoftFlowAsync();
    }

    private async void NekoIdMicrosoftLink_Click(object sender, RoutedEventArgs e)
    {
        var active = _services.NekoId.Active;
        if (active is null) return;
        if (active.HasMicrosoft)
        {
            var confirmed = await _services.Ui.ConfirmAsync(
                "Отвязать Microsoft?",
                $"Microsoft «{active.MicrosoftName ?? active.MicrosoftUuid}» больше не будет привязан к NekoID «{active.Id}». Аккаунт Microsoft в списке лаунчера останется.",
                "Отвязать");
            if (!confirmed) return;
            try
            {
                await _services.NekoId.UnlinkMicrosoftAsync(active);
                _services.Ui.ShowToast("Microsoft отвязан", $"{active.Id} · режим offline", ToastKind.Info);
            }
            catch (Exception ex)
            {
                _services.Ui.ShowToast("Не удалось отвязать Microsoft", ex.Message, ToastKind.Warning);
            }
            return;
        }
        if (_services.Accounts.Active is { IsMicrosoft: true } existing)
        {
            try
            {
                await _services.NekoId.SignInOrLinkMicrosoftAsync(existing);
                _services.Ui.ShowToast("Microsoft привязан", $"{existing.Name} → {active.Id}", ToastKind.Success);
            }
            catch (Exception ex)
            {
                _services.Ui.ShowToast("Не удалось привязать Microsoft", ex.Message, ToastKind.Error);
            }
            return;
        }
        await BeginMicrosoftFlowAsync();
    }

    private async void MicrosoftLogin_Click(object sender, RoutedEventArgs e) => await BeginMicrosoftFlowAsync();

    private async Task BeginMicrosoftFlowAsync()
    {
        var clientId = _services.Accounts.MicrosoftClientId;
        if (string.IsNullOrWhiteSpace(clientId))
        {
            _services.Ui.ShowToast("Microsoft-вход не настроен", "Укажите Client ID приложения Microsoft в настройках лаунчера.", ToastKind.Warning);
            _services.Ui.Navigate("settings");
            return;
        }

        MicrosoftDeviceCode code;
        try
        {
            code = await _services.Microsoft.StartDeviceCodeAsync(clientId);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось начать вход", ex.Message, ToastKind.Error);
            return;
        }

        var dialog = new DeviceCodeDialog(
            "Вход через Microsoft",
            "Откройте страницу входа, введите код и разрешите доступ. Пароль вводится только на сайте Microsoft.",
            code.UserCode,
            code.VerificationUriComplete ?? code.VerificationUri,
            "Код готов. Ожидаем подтверждение на сайте Microsoft…");
        _services.Ui.ShowDialog(dialog, 540);
        _ = PollMicrosoftAsync(dialog, code, clientId);
    }

    private async Task PollMicrosoftAsync(DeviceCodeDialog dialog, MicrosoftDeviceCode code, string clientId)
    {
        try
        {
            var account = await _services.Accounts.SignInMicrosoftAsync(code, text => dialog.SetStatus(text), dialog.Token);
            try
            {
                var neko = await _services.NekoId.SignInOrLinkMicrosoftAsync(account);
                dialog.CompleteSuccess($"Вход выполнен: {account.Name} · NekoID {neko.Id}");
                _services.Ui.ShowToast("Microsoft-аккаунт добавлен", $"{account.Name} · NekoID {neko.Id} · режим online", ToastKind.Success);
            }
            catch (Exception linkEx)
            {
                dialog.CompleteSuccess($"Вход выполнен: {account.Name}");
                _services.Ui.ShowToast("Microsoft-аккаунт добавлен", $"{account.Name} · NekoID не привязан: {linkEx.Message}", ToastKind.Warning);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            dialog.SetError(ex.Message);
        }
    }

    private async void RefreshCapes_Click(object sender, RoutedEventArgs e)
    {
        _capesAccountId = null;
        await RefreshAsync();
    }

    private async void ResetCape_Click(object sender, RoutedEventArgs e)
    {
        var account = _services.Accounts.Active;
        if (account is not { IsMicrosoft: true }) return;
        try
        {
            CapesStatusText.Text = "Снимаем плащ…";
            await _services.Accounts.ResetMicrosoftCapeAsync(account);
            _services.Ui.ShowToast("Плащ снят", account.Name, ToastKind.Success);
            await LoadCapesAsync();
        }
        catch (Exception ex)
        {
            CapesStatusText.Text = ex.Message;
            _services.Ui.ShowToast("Не удалось снять плащ", ex.Message, ToastKind.Error);
        }
    }

    private async void CapeApply_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: MinecraftCape cape }) return;
        var account = _services.Accounts.Active;
        if (account is not { IsMicrosoft: true }) return;
        try
        {
            CapesStatusText.Text = $"Надеваем плащ «{cape.DisplayName}»…";
            await _services.Accounts.ActivateMicrosoftCapeAsync(account, cape.Id);
            _services.Ui.ShowToast("Плащ надет", cape.DisplayName, ToastKind.Success);
            await LoadCapesAsync();
        }
        catch (Exception ex)
        {
            CapesStatusText.Text = ex.Message;
            _services.Ui.ShowToast("Не удалось надеть плащ", ex.Message, ToastKind.Error);
        }
    }
}
