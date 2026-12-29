using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using NekoCraft.Launcher.Dialogs;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Views;

/// <summary>Строка списка аккаунтов: круглый аватар, статус сессии и быстрые действия.</summary>
public sealed class AccountCardVm
{
    public Account Account { get; init; } = null!;
    public string Name { get; init; } = string.Empty;
    public string Initial { get; init; } = "?";
    public string KindBadge { get; init; } = string.Empty;
    public string UuidShortText { get; init; } = string.Empty;
    public string StatusText { get; init; } = string.Empty;
    public string LastUsedText { get; init; } = string.Empty;
    public bool IsActive { get; init; }
    public bool IsOffline { get; init; }
    public bool CanActivate { get; init; }
    public bool HasLastUsed { get; init; }
    public IBrush AvatarBrush { get; init; } = Brushes.Gray;
    public IBrush StatusBrush { get; init; } = Brushes.Gray;
    public IBrush StatusForeground { get; init; } = Brushes.White;
    public IBrush StatusPillBackground { get; init; } = Brushes.Transparent;
    public IBrush StatusPillBorder { get; init; } = Brushes.Transparent;
}

public sealed class CapeVm
{
    public string Name { get; init; } = string.Empty;
    public string StateText { get; init; } = string.Empty;
    public bool IsActive { get; init; }
    public bool CanActivate => !IsActive;
    public string CapeId { get; init; } = string.Empty;
    public Account Account { get; init; } = null!;
}

public partial class AccountsPage : UserControl, IPage
{
    private readonly AppServices _services;
    private bool _refreshing;

    public AccountsPage() : this(App.Services) { }

    public AccountsPage(AppServices services)
    {
        _services = services;
        InitializeComponent();
        services.Accounts.Changed += OnAccountsChanged;
    }

    private void OnAccountsChanged(object? sender, EventArgs e)
    {
        if (_refreshing) return;
        Dispatcher.UIThread.Post(() => _ = RefreshAllAsync());
    }

    public Task OnActivatedAsync() => RefreshAllAsync();

    private async Task RefreshAllAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        try
        {
            var active = _services.Accounts.Active;
            var accent = Application.Current?.FindResource("AccentBrush") as IBrush ?? Brushes.Gray;
            ActiveInitial.Text = active?.Initial ?? "?";
            ActiveNameText.Text = active?.Name ?? "Офлайн-профиль";
            ActiveKindText.Text = active?.KindBadge ?? "Активный аккаунт не выбран";
            ActiveAvatar.Background = active is null ? accent : KindBrush(active.Kind);
            ActiveDot.Fill = active is null ? accent : StatusColor(active).Brush;
            ActiveBadgeText.Text = active is null
                ? "НЕ ВЫБРАН"
                : active.Kind is AccountKind.Microsoft or AccountKind.ElyBy ? "ОНЛАЙН" : "ЛОКАЛЬНЫЙ";
            ActiveStatusText.Text = active is null ? "выберите аккаунт из списка ниже" : StatusColor(active).Label;
            ActivePlayButton.IsEnabled = active is not null;

            var clientId = _services.Accounts.MicrosoftClientId;
            MsStatusText.Text = string.IsNullOrWhiteSpace(clientId)
                ? "Client ID Microsoft не указан — вход выключен. Добавьте его в «Настройки → Microsoft»."
                : $"Client ID: {clientId[..Math.Min(8, clientId.Length)]}… · пароль вводится только на сайте Microsoft";

            var accounts = _services.Accounts.Accounts.ToList();
            var cards = accounts.Select(BuildCard).ToList();
            AccountsList.ItemsSource = cards;
            AccountsCountText.Text = accounts.Count == 0 ? string.Empty : $"{accounts.Count} шт.";
            EmptyAccountsText.IsVisible = accounts.Count == 0;

            await ReloadCapesAsync();
        }
        finally
        {
            _refreshing = false;
        }
    }

    private static AccountCardVm BuildCard(Account account)
    {
        var status = StatusColor(account);
        string uuid = account.ShortUuid;
        var uuidText = uuid.Length == 0 ? "UUID не задан" : $"UUID {uuid}…";
        var lastUsed = string.Empty;
        var hasLastUsed = false;
        if (account.LastUsedUtc is { } used)
        {
            var local = used.ToLocalTime();
            lastUsed = local.Date == DateTime.Today
                ? $"заходил сегодня в {local:HH:mm}"
                : $"заходил {local:d MMM yyyy}";
            hasLastUsed = true;
        }
        return new AccountCardVm
        {
            Account = account,
            Name = account.Name,
            Initial = account.Initial,
            KindBadge = account.KindBadge,
            UuidShortText = uuidText,
            StatusText = status.Label,
            LastUsedText = lastUsed,
            HasLastUsed = hasLastUsed,
            IsActive = account.IsActive,
            IsOffline = account.IsOffline,
            CanActivate = account.CanActivate,
            AvatarBrush = KindBrush(account.Kind),
            StatusBrush = status.Brush,
            StatusForeground = status.Foreground,
            StatusPillBackground = status.Background,
            StatusPillBorder = status.Border
        };
    }

    private static (string Label, IBrush Brush, IBrush Foreground, IBrush Background, IBrush Border) StatusColor(Account account)
    {
        if (account.IsOffline)
            return ("ЛОКАЛЬНЫЙ", Solid("#9BA6B2"), Solid("#C3CCD6"), Solid("#1E242C"), Solid("#2D353F"));
        if (account.ExpiresUtc is { } expires && expires <= DateTime.UtcNow)
            return ("СЕССИЯ ИСТЕКЛА", Solid("#E8B04A"), Solid("#F3C46B"), Solid("#33291A"), Solid("#5A4520"));
        return ("В СЕТИ", Solid("#4BD08B"), Solid("#7BE3A8"), Solid("#14352A"), Solid("#1F5A43"));
    }

    private static IBrush KindBrush(AccountKind kind)
    {
        var (from, to) = kind switch
        {
            AccountKind.Microsoft => ("#4B8FD8", "#1F4C7A"),
            AccountKind.ElyBy => ("#19B583", "#0B5A42"),
            _ => ("#6B7686", "#2E3642")
        };
        return new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops =
            {
                new GradientStop(Color.Parse(from), 0),
                new GradientStop(Color.Parse(to), 1)
            }
        };
    }

    private static IBrush Solid(string hex) => new SolidColorBrush(Color.Parse(hex));

    private void HeroPlay_Click(object? sender, RoutedEventArgs e)
    {
        if (_services.Accounts.Active is null) return;
        _ = _services.Launcher.PlaySelectedAsync();
    }

    private async Task ReloadCapesAsync()
    {
        var account = _services.Accounts.Active;
        if (account is null || account.Kind != AccountKind.Microsoft)
        {
            CapesCard.IsVisible = false;
            CapesList.ItemsSource = null;
            return;
        }
        CapesCard.IsVisible = true;
        CapesStatusText.Text = "Загружаем плащи…";
        CapesList.ItemsSource = null;
        try
        {
            var profile = await _services.Accounts.GetMicrosoftProfileAsync(account);
            var capes = profile.Capes.OrderByDescending(c => c.IsActive).ToList();
            if (capes.Count == 0)
            {
                CapesStatusText.Text = "Найдено плащей: 0 · у аккаунта нет официальных плащей.";
                return;
            }
            var activeCape = capes.FirstOrDefault(c => c.IsActive);
            CapesStatusText.Text = $"Найдено плащей: {capes.Count}" + (activeCape is not null ? $" · надет: {activeCape.DisplayName}" : " · ни один не надет");
            var list = capes.Select(c => new CapeVm
            {
                Name = c.DisplayName,
                StateText = c.IsActive ? "Надет сейчас" : (string.IsNullOrWhiteSpace(c.State) ? "Доступен" : c.State!),
                IsActive = c.IsActive,
                CapeId = c.Id,
                Account = account
            }).ToList();
            CapesList.ItemsSource = list;
        }
        catch (Exception ex)
        {
            CapesStatusText.Text = "Не удалось загрузить плащи: " + ex.Message + " Если сессия истекла, войдите через Microsoft заново.";
        }
    }

    private async void OfflineAdd_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        var nick = await InputDialog.ShowAsync(owner, new InputDialogOptions(
            "Новый офлайн-аккаунт",
            "Локальный профиль без входа. Ник и UUID попадут в Minecraft при запуске.",
            Placeholder: "Например, NekoSteve",
            Hint: "3–16 символов: латиница, цифры и подчёркивание. Ник можно изменить позже.",
            OkText: "Создать",
            MaxLength: 16,
            Validate: value =>
            {
                if (!ProfileService.IsValidNickname(value))
                    return (false, "Ник: 3–16 символов, только латиница, цифры и подчёркивание.");
                if (_services.Accounts.Accounts.Any(a => a.IsOffline && string.Equals(a.Name, value, StringComparison.OrdinalIgnoreCase)))
                    return (false, "Аккаунт с таким ником уже есть в списке.");
                return (true, null);
            }));
        if (nick is null) return;
        try
        {
            var account = await _services.Accounts.AddOfflineAsync(nick);
            _services.Ui.ShowToast("Офлайн-аккаунт добавлен", $"{account.Name} · режим offline", ToastKind.Success);
            await RefreshAllAsync();
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось создать аккаунт", ex.Message, ToastKind.Error);
        }
    }

    private async void Activate_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: AccountCardVm vm }) return;
        var account = vm.Account;
        try
        {
            await _services.Accounts.SetActiveAsync(account);
            _services.Ui.ShowToast("Активный аккаунт", $"{account.Name} · {account.KindText}", ToastKind.Success);
            await RefreshAllAsync();
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось выбрать аккаунт", ex.Message, ToastKind.Error);
        }
    }

    private async void Rename_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: AccountCardVm vm } || TopLevel.GetTopLevel(this) is not Window owner) return;
        var account = vm.Account;
        var nick = await InputDialog.ShowAsync(owner, new InputDialogOptions(
            "Переименовать офлайн-аккаунт",
            $"Новый ник для «{account.Name}». UUID пересчитается вместе с ником.",
            Initial: account.Name,
            Hint: "3–16 символов: латиница, цифры и подчёркивание.",
            OkText: "Сохранить",
            MaxLength: 16,
            Validate: value =>
            {
                if (!ProfileService.IsValidNickname(value))
                    return (false, "Ник: 3–16 символов, только латиница, цифры и подчёркивание.");
                if (_services.Accounts.Accounts.Any(a => !ReferenceEquals(a, account) && a.IsOffline && string.Equals(a.Name, value, StringComparison.OrdinalIgnoreCase)))
                    return (false, "Аккаунт с таким ником уже есть в списке.");
                return (true, null);
            }));
        if (nick is null) return;
        try
        {
            await _services.Accounts.RenameOfflineAsync(account, nick);
            _services.Ui.ShowToast("Аккаунт переименован", $"{account.Name} · {account.KindText}", ToastKind.Success);
            await RefreshAllAsync();
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось переименовать", ex.Message, ToastKind.Error);
        }
    }

    private async void Delete_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: AccountCardVm vm }) return;
        var account = vm.Account;
        var extra = account.Kind is AccountKind.Microsoft or AccountKind.ElyBy ? " Токены входа будут удалены с компьютера." : string.Empty;
        var ok = await _services.Ui.ConfirmAsync("Удалить аккаунт?", $"Аккаунт «{account.Name}» ({account.KindText}) исчезнет из лаунчера.{extra}", "Удалить");
        if (!ok) return;
        try
        {
            await _services.Accounts.RemoveAsync(account);
            _services.Ui.ShowToast("Аккаунт удалён", account.Name, ToastKind.Success);
            await RefreshAllAsync();
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось удалить аккаунт", ex.Message, ToastKind.Error);
        }
    }

    private async void ElyLogin_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        try
        {
            var account = await ElyByLoginDialog.ShowAsync(owner, _services);
            if (account is null) return;
            _services.Ui.ShowToast("Ely.by-аккаунт добавлен", $"{account.Name} · режим online", ToastKind.Success);
            await RefreshAllAsync();
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось войти в Ely.by", ex.Message, ToastKind.Error);
        }
    }

    private void ElyRegister_Click(object? sender, RoutedEventArgs e)
    {
        UIService.OpenUrl(ElyByLoginDialog.RegisterUrl);
        _services.Ui.ShowToast("Регистрация Ely.by", "Открыли страницу регистрации в браузере. Создайте аккаунт и войдите кнопкой «Войти в Ely.by».", ToastKind.Info);
    }

    private void ElySite_Click(object? sender, RoutedEventArgs e) => _services.Ui.OpenEly("https://ely.by/");

    private async void MsLogin_Click(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        var clientId = _services.Accounts.MicrosoftClientId;
        if (string.IsNullOrWhiteSpace(clientId))
        {
            _services.Ui.ShowToast("Microsoft-вход не настроен", "Укажите Client ID приложения Microsoft в разделе «Настройки».", ToastKind.Warning);
            _services.Ui.Navigate("settings");
            return;
        }
        try
        {
            var code = await _services.Microsoft.StartDeviceCodeAsync(clientId);
            var account = await DeviceCodeDialog.ShowAsync(owner, _services, code);
            if (account is null) return;
            _services.Ui.ShowToast("Microsoft-аккаунт добавлен", $"{account.Name} · режим online", ToastKind.Success);
            await RefreshAllAsync();
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось войти через Microsoft", ex.Message, ToastKind.Error);
        }
    }

    private async void CapesRefresh_Click(object? sender, RoutedEventArgs e) => await ReloadCapesAsync();

    private async void CapeActivate_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: CapeVm cape }) return;
        try
        {
            await _services.Accounts.ActivateMicrosoftCapeAsync(cape.Account, cape.CapeId);
            _services.Ui.ShowToast("Плащ надет", cape.Name, ToastKind.Success);
            await ReloadCapesAsync();
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось надеть плащ", ex.Message, ToastKind.Error);
        }
    }

    private async void CapeReset_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: CapeVm cape }) return;
        try
        {
            await _services.Accounts.ResetMicrosoftCapeAsync(cape.Account);
            _services.Ui.ShowToast("Плащ снят", cape.Name, ToastKind.Success);
            await ReloadCapesAsync();
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось снять плащ", ex.Message, ToastKind.Error);
        }
    }
}
