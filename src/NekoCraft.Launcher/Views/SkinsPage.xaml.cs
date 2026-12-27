using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Views;

public partial class SkinsPage : UserControl, IPage
{
    private readonly AppServices _services;
    private readonly Image[] _preview;
    private readonly TextBlock[] _empty;
    private readonly TextBlock[] _name;
    private readonly TextBlock[] _caption;
    private readonly CheckBox[] _slim;
    private readonly Border[] _badge;
    private readonly Button[] _activate;
    private readonly Button[] _delete;

    public SkinsPage() : this(App.Services) { }

    public SkinsPage(AppServices services)
    {
        _services = services;
        InitializeComponent();
        _preview = new[] { Preview1, Preview2 };
        _empty = new[] { PreviewEmpty1, PreviewEmpty2 };
        _name = new[] { SlotName1, SlotName2 };
        _caption = new[] { SlotCaption1, SlotCaption2 };
        _slim = new[] { Slim1, Slim2 };
        _badge = new[] { SlotBadge1, SlotBadge2 };
        _activate = new[] { ActivateSkin1, ActivateSkin2 };
        _delete = new[] { DeleteSkin1, DeleteSkin2 };
        services.Profile.Changed += OnChanged;
        services.Accounts.Changed += OnChanged;
        RefreshAll();
    }

    private void OnChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.UIThread.CheckAccess()) RefreshAll();
        else Dispatcher.UIThread.Post(RefreshAll);
    }

    public Task OnActivatedAsync()
    {
        RefreshAll();
        return Task.CompletedTask;
    }

    private void RefreshAll()
    {
        var activeIndex = _services.Profile.ActiveSlotIndex;
        for (var i = 0; i < 2; i++)
        {
            var slot = _services.Profile.Slot(i);
            var has = slot.HasSkin;
            Bitmap? bitmap = null;
            if (has)
            {
                try { bitmap = ProfileService.LoadBitmap(slot.FilePath); }
                catch { bitmap = null; }
            }
            _empty[i].IsVisible = bitmap is null;
            _preview[i].Source = bitmap;
            _preview[i].IsVisible = bitmap is not null;
            _name[i].Text = has ? slot.DisplayName : "Скин не выбран";
            _caption[i].Text = has
                ? $"{slot.ModelText} · {slot.Source}"
                : "PNG 64×64 или 64×32. Можно загрузить файл или скачать по нику.";
            _badge[i].IsVisible = has && activeIndex == i;
            _slim[i].IsChecked = slot.IsSlim;
            _slim[i].IsEnabled = has;
            _activate[i].IsVisible = has && activeIndex != i;
            _delete[i].IsVisible = has;
        }

        var state = _services.Profile.State;
        var hasCape = state.HasCape;
        IImage? capePreview = null;
        if (hasCape)
        {
            try
            {
                var texture = ProfileService.LoadBitmap(state.CapePath);
                capePreview = ProfileService.MakeCapePreview(texture);
            }
            catch { capePreview = null; }
        }
        CapeEmpty.IsVisible = capePreview is null;
        CapePreview.Source = capePreview;
        CapePreview.IsVisible = capePreview is not null;
        CapeNameText.Text = hasCape ? (string.IsNullOrWhiteSpace(state.CapeName) ? "Плащ" : state.CapeName) : "Плащ не выбран";
        CapeHintText.Text = hasCape
            ? state.CapeMetaText
            : "Загрузите PNG-плащ (64×32 или 22×17) — он появится в библиотеке лаунчера.";
        DeleteCapeButton.IsVisible = hasCape;

        var account = _services.Accounts.Active;
        var accent = Application.Current?.FindResource("AccentBrush") as IBrush ?? Brushes.Gray;
        AccountBadgeText.Text = account?.Initial ?? "?";
        AccountBadge.Background = account?.AvatarBrush ?? accent;
        AccountTitleText.Text = account is null ? "Офлайн-профиль" : $"{account.KindText} · {account.Name}";
        var isMs = account?.Kind == AccountKind.Microsoft;
        MsSendButton.IsVisible = isMs;
        MsSendButton.Content = "Отправить скин в Microsoft";
        MsSendButton.IsEnabled = isMs && _services.Profile.ActiveSlot is { HasSkin: true };
        AccountHintText.Text = account?.Kind switch
        {
            AccountKind.Microsoft => "Активный аккаунт Microsoft. Скин из локальной библиотеки можно отправить в профиль Minecraft Java Edition кнопкой сверху — его увидят игроки в лицензионной игре. Официальный плащ выбирается на вкладке «Аккаунты».",
            AccountKind.ElyBy => "Активный аккаунт Ely.by. Скин и плащ для игры на серверах Ely.by меняются на сайте ely.by (кнопка «Открыть Ely.by»). Локальная библиотека ниже остаётся для предпросмотра.",
            _ => "Активный офлайн-профиль. Лаунчер хранит скин и плащ локально. Ванильный Minecraft не берёт скин офлайн-игрока из лаунчера — чтобы скин видели другие, войдите через Ely.by и загрузите его на ely.by."
        };
    }

    private static int? SlotIndex(object? sender)
        => sender is Control { Tag: string tag } && int.TryParse(tag, out var idx) ? idx : null;

    private async void PickSkin_Click(object? sender, RoutedEventArgs e)
    {
        var index = SlotIndex(sender);
        if (index is null) return;
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null) return;
        try
        {
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Выберите PNG-файл скина",
                AllowMultiple = false,
                FileTypeFilter = new[] { new FilePickerFileType("PNG-изображение") { Patterns = new[] { "*.png" } } }
            });
            var path = files.FirstOrDefault()?.TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(path)) return;
            var info = await _services.Profile.ImportSkinAsync(path, index.Value, "Импорт");
            _services.Ui.ShowToast("Скин загружен", $"Слот {index.Value + 1} · {info.Width}×{info.Height} · {(info.IsSlim ? "Slim" : "Classic")}", ToastKind.Success);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось загрузить скин", ex.Message, ToastKind.Error);
        }
    }

    private async void Slim_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not CheckBox { Tag: string tag } box || !int.TryParse(tag, out var index)) return;
        try
        {
            await _services.Profile.SetSlimAsync(index, box.IsChecked == true);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось изменить модель", ex.Message, ToastKind.Error);
            RefreshAll();
        }
    }

    private async void ActivateSlot_Click(object? sender, RoutedEventArgs e)
    {
        var index = SlotIndex(sender);
        if (index is null) return;
        try
        {
            await _services.Profile.ActivateSlotAsync(index.Value);
            _services.Ui.ShowToast("Скин активирован", $"Слот {index.Value + 1}", ToastKind.Success);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось активировать скин", ex.Message, ToastKind.Error);
        }
    }

    private async void DeleteSlot_Click(object? sender, RoutedEventArgs e)
    {
        var index = SlotIndex(sender);
        if (index is null) return;
        var slot = _services.Profile.Slot(index.Value);
        if (!slot.HasSkin) return;
        var ok = await _services.Ui.ConfirmAsync("Удалить скин из слота?", $"«{slot.DisplayName}» будет удалён из локальной библиотеки.", "Удалить");
        if (!ok) return;
        try
        {
            await _services.Profile.DeleteSlotAsync(index.Value);
            _services.Ui.ShowToast("Скин удалён", $"Слот {index.Value + 1}", ToastKind.Success);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось удалить скин", ex.Message, ToastKind.Error);
        }
    }

    private async void Download_Click(object? sender, RoutedEventArgs e)
    {
        var nick = NickBox.Text?.Trim() ?? string.Empty;
        if (!ProfileService.IsValidNickname(nick))
        {
            _services.Ui.ShowToast("Проверьте ник", "Ник для поиска скина: 3–16 символов, латиница, цифры и подчёркивание.", ToastKind.Warning);
            NickBox.Focus();
            return;
        }
        var target = !_services.Profile.Slot(0).HasSkin ? 0 : !_services.Profile.Slot(1).HasSkin ? 1 : _services.Profile.ActiveSlotIndex;
        try
        {
            var result = await _services.Profile.DownloadSkinAsync(nick, target);
            _services.Ui.ShowToast("Скин загружен", $"{result.ResolvedName} → слот {result.SlotIndex + 1}", ToastKind.Success);
            NickBox.Text = string.Empty;
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось скачать скин", ex.Message, ToastKind.Error);
        }
    }

    private async void PickCape_Click(object? sender, RoutedEventArgs e)
    {
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null) return;
        try
        {
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Выберите PNG-файл плаща",
                AllowMultiple = false,
                FileTypeFilter = new[] { new FilePickerFileType("PNG-изображение") { Patterns = new[] { "*.png" } } }
            });
            var path = files.FirstOrDefault()?.TryGetLocalPath();
            if (string.IsNullOrWhiteSpace(path)) return;
            await _services.Profile.ImportCapeAsync(path, "Импорт");
            _services.Ui.ShowToast("Плащ загружен", "Он появится в локальной библиотеке лаунчера.", ToastKind.Success);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось загрузить плащ", ex.Message, ToastKind.Error);
        }
    }

    private async void DeleteCape_Click(object? sender, RoutedEventArgs e)
    {
        if (!_services.Profile.State.HasCape) return;
        var ok = await _services.Ui.ConfirmAsync("Удалить плащ?", "Локальный плащ будет удалён из библиотеки.", "Удалить");
        if (!ok) return;
        try
        {
            await _services.Profile.DeleteCapeAsync();
            _services.Ui.ShowToast("Плащ удалён", string.Empty, ToastKind.Success);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось удалить плащ", ex.Message, ToastKind.Error);
        }
    }

    private async void SendMs_Click(object? sender, RoutedEventArgs e)
    {
        var account = _services.Accounts.Active;
        if (account?.Kind != AccountKind.Microsoft)
        {
            _services.Ui.ShowToast("Нужен Microsoft-аккаунт", "Войдите через Microsoft на вкладке «Аккаунты», чтобы отправлять скин в профиль Minecraft.", ToastKind.Warning);
            _services.Ui.Navigate("accounts");
            return;
        }
        var slot = _services.Profile.ActiveSlot;
        if (slot is null || !slot.HasSkin || string.IsNullOrWhiteSpace(slot.FilePath))
        {
            _services.Ui.ShowToast("Нет активного скина", "Загрузите скин в слот и активируйте его.", ToastKind.Warning);
            return;
        }
        MsSendButton.IsEnabled = false;
        try
        {
            var bytes = await File.ReadAllBytesAsync(slot.FilePath);
            await _services.Accounts.UploadMicrosoftSkinAsync(account, bytes, slot.IsSlim);
            _services.Ui.ShowToast("Скин отправлен в Microsoft", $"{slot.DisplayName} · {(slot.IsSlim ? "Slim" : "Classic")} · изменения появятся в игре в течение пары минут.", ToastKind.Success);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось отправить скин", ex.Message, ToastKind.Error);
        }
        finally
        {
            RefreshAll();
        }
    }

    private void OpenEly_Click(object? sender, RoutedEventArgs e) => _services.Ui.OpenEly("https://ely.by/");
}
