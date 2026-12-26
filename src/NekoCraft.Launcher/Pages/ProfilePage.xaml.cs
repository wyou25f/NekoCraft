using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using NekoCraft.Launcher.Controls;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;
using NekoCraft.Launcher.Theme;
using SkinView = NekoCraft.Launcher.Controls.SkinView;

namespace NekoCraft.Launcher.Pages;

public partial class ProfilePage : UserControl
{
    private readonly AppServices _services;
    private bool _syncing;
    private bool _busy;

    public ProfilePage(AppServices services)
    {
        _services = services;
        InitializeComponent();
        _services.Profile.Changed += (_, _) => Refresh();
        _services.Accounts.Changed += (_, _) => Refresh();
        Loaded += (_, _) => Refresh();
        Refresh();
    }

    private void Refresh()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(Refresh));
            return;
        }
        _syncing = true;
        try
        {
            var state = _services.Profile.State;
            var account = _services.Accounts.Active;
            var isMicrosoft = account?.Kind == AccountKind.Microsoft;
            var nickname = string.IsNullOrWhiteSpace(account?.Name) ? state.Nickname : account!.Name;
            var nicknameValid = ProfileService.IsValidNickname(NicknameBox.Text.Trim());

            if (!NicknameBox.IsKeyboardFocusWithin || string.Equals(NicknameBox.Text, nickname, StringComparison.Ordinal))
                NicknameBox.Text = nickname;

            NicknameBox.IsEnabled = !isMicrosoft && !_busy;
            AccountStateText.Text = isMicrosoft ? "microsoft" : "офлайн";
            AccountStateText.Foreground = (Brush)FindResource(isMicrosoft ? "AccentBrush" : "WarningBrush");
            AccountTitleText.Text = isMicrosoft ? "Microsoft-аккаунт" : "Офлайн-профиль";
            AccountSubtitleText.Text = isMicrosoft
                ? $"Лицензионный вход · {account?.ShortUuid}"
                : "Локальный UUID · интернет не нужен";
            AvatarInitial.Text = string.IsNullOrEmpty(nickname) ? "?" : nickname[..1].ToUpperInvariant();

            // Верхняя плашка статуса.
            if (isMicrosoft)
            {
                AccountPill.Background = (Brush)FindResource("SuccessSoftBrush");
                AccountPill.BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0x4B, 0xE3, 0xB0));
                AccountPillIcon.Data = (Geometry)FindResource("IconCheckShield");
                AccountPillIcon.Fill = (Brush)FindResource("AccentBrush");
                AccountPillText.Text = "Microsoft подключён";
                AccountPillText.Foreground = (Brush)FindResource("AccentBrush");
            }
            else
            {
                AccountPill.Background = (Brush)FindResource("WarningSoftBrush");
                AccountPill.BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xC5, 0x6E));
                AccountPillIcon.Data = (Geometry)FindResource("IconLock");
                AccountPillIcon.Fill = (Brush)FindResource("WarningBrush");
                AccountPillText.Text = "Офлайн-режим";
                AccountPillText.Foreground = (Brush)FindResource("WarningBrush");
            }

            // Карточки способов входа.
            OfflineProviderCard.Opacity = isMicrosoft ? 0.55 : 1;
            OfflineProviderCard.Background = isMicrosoft
                ? new SolidColorBrush(Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF))
                : (Brush)FindResource("AccentGhostBrush");
            OfflineProviderCard.BorderBrush = (Brush)FindResource(isMicrosoft ? "StrokeSoftBrush" : "AccentBrush");
            MicrosoftProviderBorder.BorderBrush = isMicrosoft
                ? (Brush)FindResource("AccentBrush")
                : new SolidColorBrush(Color.FromArgb(0x20, 0xFF, 0xFF, 0xFF));
            MicrosoftProviderBorder.Background = isMicrosoft
                ? (Brush)FindResource("AccentGhostBrush")
                : new SolidColorBrush(Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF));
            MicrosoftProviderIconBadge.Background = isMicrosoft
                ? (Brush)FindResource("AccentSoftBrush")
                : new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
            MicrosoftCardSubtitle.Text = isMicrosoft
                ? "Активный лицензионный аккаунт"
                : string.IsNullOrWhiteSpace(_services.Accounts.MicrosoftClientId)
                    ? "Нажмите, чтобы настроить вход"
                    : "Войти по коду устройства";
            MicrosoftCardBadge.Text = isMicrosoft ? "активен" : "войти";

            AccountInfoText.Text = isMicrosoft
                ? "Minecraft запускается с лицензионным токеном Microsoft: ник и UUID берутся из вашего профиля, токен обновляется автоматически. Аккаунтами и официальными плащами управляйте на экране «Аккаунты»."
                : string.IsNullOrWhiteSpace(_services.Accounts.MicrosoftClientId)
                    ? "Сейчас активен офлайн-профиль: ник и локальный UUID. Чтобы войти в лицензионный аккаунт, укажите Microsoft Client ID в настройках."
                    : "Сейчас активен офлайн-профиль: ник и локальный UUID. Лицензионный вход доступен на экране «Аккаунты».";

            LaunchInfoText.Text = isMicrosoft
                ? "Minecraft получает ник, UUID и токен активного Microsoft-аккаунта. Скин можно отправить в профиль Microsoft кнопкой ниже."
                : "Ник активного офлайн-аккаунта получает Minecraft вместе с локальным UUID. Скины и плащи хранятся в библиотеке лаунчера.";

            SaveNicknameButton.IsEnabled = !_busy && !isMicrosoft
                && nicknameValid
                && !string.Equals(NicknameBox.Text.Trim(), nickname, StringComparison.Ordinal);
            NicknameBox.BorderBrush = null;
            if (isMicrosoft)
            {
                NicknameHint.Text = "Ник задан вашим Microsoft-аккаунтом и меняется только в профиле Minecraft.";
                NicknameHint.Foreground = (Brush)FindResource("TextMutedBrush");
            }
            else
            {
                NicknameHint.Text = nicknameValid
                    ? "Так вас увидят в одиночной игре и на серверах."
                    : "Ник: 3–16 символов, только латиница, цифры и подчёркивание.";
                NicknameHint.Foreground = nicknameValid
                    ? (Brush)FindResource("TextMutedBrush")
                    : (Brush)FindResource("WarningBrush");
            }

            SkinHonestText.Text = isMicrosoft
                ? "Скин из библиотеки виден в лаунчере. Кнопка «Отправить скин в Minecraft» загружает активный скин в ваш профиль Microsoft — его увидят игроки в лицензионной игре. Для официального плаща наденьте его на экране «Аккаунты»."
                : "Лаунчер хранит и показывает скин и плащ локально. Ванильный Minecraft не берёт скин офлайн-игрока из лаунчера — чтобы скин видели другие, войдите через Microsoft и отправьте его в профиль.";

            var activeIndex = _services.Profile.ActiveSlotIndex;
            var active = _services.Profile.Slot(activeIndex);
            var activeBitmap = ProfileService.LoadBitmap(active.FilePath);

            AvatarSkin.Skin = activeBitmap;
            AvatarSkin.IsSlim = active.IsSlim;
            AvatarSkin.Visibility = activeBitmap is null ? Visibility.Collapsed : Visibility.Visible;
            AvatarInitial.Visibility = activeBitmap is null ? Visibility.Visible : Visibility.Collapsed;

            BigSkinPreview.Skin = activeBitmap;
            BigSkinPreview.IsSlim = active.IsSlim;
            PreviewEmpty.Visibility = activeBitmap is null ? Visibility.Visible : Visibility.Collapsed;
            ActiveSkinName.Text = activeBitmap is null ? "Скин не выбран" : active.DisplayName;
            ActiveSkinMeta.Text = activeBitmap is null
                ? "Добавьте PNG или скачайте по нику"
                : $"{active.ModelText} · {active.Source} · {active.AddedText.ToLowerInvariant()}";
            ActiveSlotText.Text = activeIndex == 0 ? "СЛОТ 1" : "СЛОТ 2";
            ActiveSlotBadge.Visibility = activeBitmap is null ? Visibility.Collapsed : Visibility.Visible;
            SkinStatusText.Text = activeBitmap is null
                ? "Скин не выбран · используется стандартный вид"
                : $"Скин из слота {activeIndex + 1} · {active.ModelText}";

            BindSlot(0, Slot1Preview, Slot1Title, Slot1Meta, Slot1Apply, Slot1Delete, Slot1ActiveBadge, Slot1Card);
            BindSlot(1, Slot2Preview, Slot2Title, Slot2Meta, Slot2Apply, Slot2Delete, Slot2ActiveBadge, Slot2Card);

            var hasActive = activeBitmap is not null;
            ClassicModeButton.IsEnabled = !_busy && hasActive;
            SlimModeButton.IsEnabled = !_busy && hasActive;
            ClassicModeButton.IsChecked = hasActive && !active.IsSlim;
            SlimModeButton.IsChecked = hasActive && active.IsSlim;
            ModelModeHint.Text = hasActive
                ? $"Слот {activeIndex + 1} · {active.ModelText}"
                : "Сначала добавьте скин";

            DownloadHint.Text = $"Скачать скин игрока «{nickname}» через Minecraft API";
            DownloadSkinButton.IsEnabled = !_busy && ProfileService.IsValidNickname(nickname);
            ImportSkinButton.IsEnabled = !_busy;
            OpenNameMcButton.IsEnabled = !_busy && ProfileService.IsValidNickname(nickname);
            OpenNameMcButton.ToolTip = ProfileService.IsValidNickname(nickname)
                ? $"Открыть профиль {nickname} на NameMC в браузере"
                : "Сначала укажите корректный ник";

            UploadMinecraftSkinButton.Visibility = isMicrosoft ? Visibility.Visible : Visibility.Collapsed;
            UploadMinecraftSkinButton.IsEnabled = !_busy && isMicrosoft && hasActive;

            // Плащ.
            var capeBitmap = ProfileService.LoadBitmap(state.CapePath);
            var capePreview = ProfileService.MakeCapePreview(capeBitmap);
            CapePreview.Source = capePreview;
            CapePreview.Visibility = capePreview is null ? Visibility.Collapsed : Visibility.Visible;
            CapePreviewEmpty.Visibility = capePreview is null ? Visibility.Visible : Visibility.Collapsed;
            CapeNameText.Text = state.HasCape ? state.CapeName : "Плащ не выбран";
            CapeMetaText.Text = state.HasCape
                ? state.CapeMetaText
                : "Выберите плащ в каталоге или импортируйте PNG 64×32, 22×17 или HD.";
            ImportCapeButton.IsEnabled = !_busy;
            DeleteCapeButton.IsEnabled = !_busy && state.HasCape;
            CapeHint.Text = isMicrosoft
                ? "Локальный плащ виден в лаунчере. Официальные плащи Microsoft можно надеть на экране «Аккаунты»."
                : "Локальный плащ виден в лаунчере; в ванильном Minecraft плащи доступны только Microsoft-аккаунту, с модом — любой.";
        }
        finally
        {
            _syncing = false;
        }
    }

    private void BindSlot(int index, SkinView preview, TextBlock title, TextBlock meta,
        Button apply, Button delete, Border activeBadge, Border card)
    {
        var slot = _services.Profile.Slot(index);
        var bitmap = ProfileService.LoadBitmap(slot.FilePath);
        preview.Skin = bitmap;
        preview.IsSlim = slot.IsSlim;
        title.Text = bitmap is null ? $"Слот {index + 1} · пусто" : $"Слот {index + 1} · {slot.DisplayName}";
        if (bitmap is null)
        {
            meta.Text = "PNG · скин не добавлен";
        }
        else
        {
            meta.Text = $"{slot.ModelText} · {slot.Source}";
        }

        var isActive = _services.Profile.ActiveSlotIndex == index;
        activeBadge.Visibility = isActive && bitmap is not null ? Visibility.Visible : Visibility.Collapsed;
        card.BorderBrush = isActive
            ? (Brush)FindResource("AccentBrush")
            : new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
        apply.IsEnabled = !_busy && bitmap is not null && !isActive;
        delete.IsEnabled = !_busy && bitmap is not null;
    }

    private async Task RunAsync(Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        Refresh();
        try
        {
            await action();
        }
        catch (SkinException ex)
        {
            ShowMessage(ex.Message, warning: true);
        }
        catch (MicrosoftAuthException ex)
        {
            ShowMessage(ex.Message, warning: true);
        }
        catch (Exception ex)
        {
            ShowMessage("Неожиданная ошибка: " + Fmt.WithoutCodes(ex.Message), warning: true);
        }
        finally
        {
            _busy = false;
            Refresh();
        }
    }

    private void ShowMessage(string text, bool warning = false, bool success = false)
    {
        SkinMessage.Text = text;
        SkinMessage.Visibility = Visibility.Visible;
        SkinMessage.Foreground = warning
            ? (Brush)FindResource("WarningBrush")
            : success ? (Brush)FindResource("AccentBrush") : (Brush)FindResource("TextSecondaryBrush");
    }

    private void NicknameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_syncing) return;
        var isMicrosoft = _services.Accounts.Active?.Kind == AccountKind.Microsoft;
        var current = _services.Accounts.Active?.Name ?? _services.Profile.State.Nickname;
        var valid = ProfileService.IsValidNickname(NicknameBox.Text.Trim());
        SaveNicknameButton.IsEnabled = !_busy && !isMicrosoft && valid
            && !string.Equals(NicknameBox.Text.Trim(), current, StringComparison.Ordinal);
        if (isMicrosoft) return;
        NicknameHint.Text = valid
            ? "Так вас увидят в одиночной игре и на серверах."
            : "Ник: 3–16 символов, только латиница, цифры и подчёркивание.";
        NicknameHint.Foreground = valid
            ? (Brush)FindResource("TextMutedBrush")
            : (Brush)FindResource("WarningBrush");
    }

    private async void SaveNickname_Click(object sender, RoutedEventArgs e)
    {
        var account = _services.Accounts.Active;
        if (account?.Kind == AccountKind.Microsoft)
        {
            ShowMessage("Ник Microsoft-аккаунта менять нельзя — он задан в профиле Minecraft.", warning: true);
            return;
        }
        var nickname = NicknameBox.Text.Trim();
        await RunAsync(async () =>
        {
            try
            {
                if (account is { Kind: AccountKind.Offline } && !string.Equals(account.Name, nickname, StringComparison.Ordinal))
                    await _services.Accounts.RenameOfflineAsync(account, nickname);
                await _services.Profile.SetNicknameAsync(nickname);
            }
            catch (MicrosoftAuthException ex)
            {
                throw new SkinException(ex.Message, ex);
            }
            _services.Ui.ShowToast("Ник сохранён", $"«{nickname}» будет использоваться при следующем запуске игры.", ToastKind.Success);
            ShowMessage("Ник обновлён. Minecraft получит его при следующем запуске.", success: true);
        });
    }

    private void MicrosoftProvider_Click(object sender, RoutedEventArgs e)
    {
        _services.Ui.Navigate("accounts");
    }

    private async void UploadMinecraftSkin_Click(object sender, RoutedEventArgs e)
    {
        var account = _services.Accounts.Active;
        if (account?.Kind != AccountKind.Microsoft)
        {
            _services.Ui.ShowToast("Нужен Microsoft-аккаунт", "Войдите через Microsoft на экране «Аккаунты», чтобы отправлять скин в Minecraft.", ToastKind.Warning);
            _services.Ui.Navigate("accounts");
            return;
        }
        var active = _services.Profile.ActiveSlot;
        if (active is null || !active.HasSkin || string.IsNullOrWhiteSpace(active.FilePath) || !File.Exists(active.FilePath))
        {
            ShowMessage("Сначала добавьте скин в активный слот.", warning: true);
            return;
        }

        await RunAsync(async () =>
        {
            var bytes = await File.ReadAllBytesAsync(active.FilePath);
            await _services.Accounts.UploadMicrosoftSkinAsync(account, bytes, active.IsSlim);
            _services.Ui.ShowToast("Скин отправлен в Minecraft",
                $"«{active.DisplayName}» · {(active.IsSlim ? "slim" : "classic")}", ToastKind.Success);
            ShowMessage("Скин загружен в ваш профиль Microsoft. Изменения появятся в игре в течение пары минут.", success: true);
        });
    }

    private async void ImportCape_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Выберите PNG-плащ Minecraft",
            Filter = "Плащ Minecraft (*.png)|*.png",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        await RunAsync(async () =>
        {
            await _services.Profile.ImportCapeAsync(dialog.FileName, "Импорт PNG");
            _services.Ui.ShowToast("Плащ добавлен", "Он виден в лаунчере на витрине профиля.", ToastKind.Success);
            ShowMessage("Плащ добавлен в локальную библиотеку.", success: true);
        });
    }

    private async void DeleteCape_Click(object sender, RoutedEventArgs e)
    {
        if (!_services.Profile.State.HasCape) return;
        var confirmed = await _services.Ui.ConfirmAsync("Убрать плащ?",
            $"«{_services.Profile.State.CapeName}» будет удалён из библиотеки лаунчера.", "Убрать");
        if (!confirmed) return;
        await RunAsync(async () =>
        {
            await _services.Profile.DeleteCapeAsync();
            ShowMessage("Плащ убран.", success: true);
        });
    }

    private async void ImportSkin_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Выберите PNG-скин Minecraft",
            Filter = "Скин Minecraft (*.png)|*.png",
            CheckFileExists = true
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

        var target = await PickTargetSlotAsync("Импорт скина");
        if (target < 0) return;

        await RunAsync(async () =>
        {
            var inspection = await _services.Profile.ImportSkinAsync(dialog.FileName, target, "Импорт PNG");
            _services.Ui.ShowToast("Скин добавлен",
                $"Слот {target + 1}: {inspection.Width}×{inspection.Height}, {(inspection.IsSlim ? "slim" : "classic")}.",
                ToastKind.Success);
            ShowMessage($"Скин добавлен в слот {target + 1} и выбран активным.", success: true);
        });
    }

    private async void DownloadSkin_Click(object sender, RoutedEventArgs e)
    {
        var nickname = _services.Profile.State.Nickname;
        var target = await PickTargetSlotAsync($"Скин {nickname}");
        if (target < 0) return;

        await RunAsync(async () =>
        {
            DownloadSkinButton.IsEnabled = false;
            ShowMessage("Скачиваем PNG скина…", warning: false);
            var result = await _services.Profile.DownloadSkinAsync(nickname, target);
            var resolved = string.Equals(result.RequestedName, result.ResolvedName, StringComparison.OrdinalIgnoreCase)
                ? result.ResolvedName
                : $"{result.RequestedName} → {result.ResolvedName}";
            _services.Ui.ShowToast("Скин скачан",
                $"Для «{resolved}» в слот {result.SlotIndex}.", ToastKind.Success);
            ShowMessage($"Скин «{resolved}» скачан и выбран активным.", success: true);
        });
    }

    /// <summary>Возвращает индекс слота или -1, если пользователь отменил замену.</summary>
    private async Task<int> PickTargetSlotAsync(string title)
    {
        var active = _services.Profile.ActiveSlotIndex;
        var empty = Enumerable.Range(0, 2).FirstOrDefault(i => !_services.Profile.Slot(i).HasSkin, -1);
        if (empty >= 0) return empty;

        var replace = await _services.Ui.ConfirmAsync(title,
            $"Оба слота заняты. Заменить скин в слоте {active + 1}?", "Заменить", danger: false);
        return replace ? active : -1;
    }

    private async void ApplySlot1_Click(object sender, RoutedEventArgs e) => await ApplySlotAsync(0);

    private async void ApplySlot2_Click(object sender, RoutedEventArgs e) => await ApplySlotAsync(1);

    private async Task ApplySlotAsync(int index)
    {
        if (!_services.Profile.Slot(index).HasSkin) return;
        await RunAsync(async () =>
        {
            await _services.Profile.ActivateSlotAsync(index);
            ShowMessage($"Активен слот {index + 1}. Скин появится в лаунчере и игре при следующем запуске.", success: true);
        });
    }

    private async void DeleteSlot1_Click(object sender, RoutedEventArgs e) => await DeleteSlotAsync(0);

    private async void DeleteSlot2_Click(object sender, RoutedEventArgs e) => await DeleteSlotAsync(1);

    private async Task DeleteSlotAsync(int index)
    {
        var slot = _services.Profile.Slot(index);
        if (!slot.HasSkin) return;
        var confirmed = await _services.Ui.ConfirmAsync("Удалить скин?",
            $"Слот {index + 1}: «{slot.DisplayName}» будет удалён из библиотеки лаунчера.", "Удалить");
        if (!confirmed) return;
        await RunAsync(async () =>
        {
            await _services.Profile.DeleteSlotAsync(index);
            if (_services.Profile.State.ActiveSlot == index + 1)
            {
                var fallback = Enumerable.Range(0, 2).FirstOrDefault(i => _services.Profile.Slot(i).HasSkin, -1);
                if (fallback >= 0) await _services.Profile.ActivateSlotAsync(fallback);
            }
            ShowMessage($"Слот {index + 1} очищен.", success: true);
        });
    }

    private async void SkinModel_Checked(object sender, RoutedEventArgs e)
    {
        if (_syncing || _busy) return;
        var slim = ReferenceEquals(sender, SlimModeButton);
        var index = _services.Profile.ActiveSlotIndex;
        if (!_services.Profile.Slot(index).HasSkin) return;
        await RunAsync(async () =>
        {
            await _services.Profile.SetSlimAsync(index, slim);
            ShowMessage(slim
                ? "Модель переключена на Slim (тонкие руки)."
                : "Модель переключена на Classic (обычные руки).", success: true);
        });
    }

    private void OpenNameMc_Click(object sender, RoutedEventArgs e)
    {
        var nickname = _services.Profile.State.Nickname;
        if (!ProfileService.IsValidNickname(nickname)) return;
        UIService.OpenUrl("https://namemc.com/profile/" + Uri.EscapeDataString(nickname));
    }
}
