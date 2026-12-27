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
        await RefreshAsync();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _services.Accounts.Changed -= OnAccountsChanged;
        _services.Settings.Changed -= OnSettingsChanged;
    }

    private void OnAccountsChanged(object? sender, EventArgs e)
        => Dispatcher.BeginInvoke(() => _ = RefreshAsync());

    private void OnSettingsChanged(object? sender, EventArgs e)
        => Dispatcher.BeginInvoke(() => _ = RefreshAsync());

    private async Task RefreshAsync()
    {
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
                ? "У этого аккаунта нет официальных плащей. Свой плащ можно загрузить на странице профиля."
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
            dialog.CompleteSuccess($"Вход выполнен: {account.Name}");
            _services.Ui.ShowToast("Microsoft-аккаунт добавлен", $"{account.Name} · режим online", ToastKind.Success);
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
