using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using NekoCraft.Launcher.Controls;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Views;

public partial class SkinsPage : UserControl, IPage
{
    private readonly AppServices _services;
    private readonly SkinAvatar[] _preview;
    private readonly StackPanel[] _empty;
    private readonly TextBlock[] _name;
    private readonly TextBlock[] _caption;
    private readonly ToggleSwitch[] _slim;
    private readonly Border[] _badge;
    private readonly Button[] _activate;
    private readonly Button[] _delete;
    private bool _showCape = true;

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
        Bitmap?[] bitmaps = new Bitmap?[2];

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
            bitmaps[i] = bitmap;

            _empty[i].IsVisible = bitmap is null;
            _preview[i].Source = bitmap;
            _preview[i].IsSlim = slot.IsSlim;
            _preview[i].IsVisible = bitmap is not null;
            _name[i].Text = has ? slot.DisplayName : "Скин не выбран";
            _caption[i].Text = has ? $"{slot.ModelText} · {slot.Source}" : "PNG 64×64 или 64×32.";
            _badge[i].IsVisible = has && activeIndex == i;
            _slim[i].IsChecked = slot.IsSlim;
            _slim[i].IsEnabled = has;
            _activate[i].IsVisible = has && activeIndex != i;
            _delete[i].IsVisible = has;
        }

        var activeSlot = _services.Profile.Slot(activeIndex);
        var activeHas = activeSlot.HasSkin && bitmaps[activeIndex] is not null;
        var activeSlim = activeSlot.IsSlim;

        HeroSlotText.Text = $"СЛОТ {activeIndex + 1}";
        HeroModelText.Text = activeHas ? (activeSlim ? "Slim" : "Classic") : "—";
        HeroActiveBadge.IsVisible = activeHas;
        HeroAvatar.Source = bitmaps[activeIndex];
        HeroAvatar.IsSlim = activeSlim;
        HeroAvatar.IsVisible = activeHas;
        HeroEmpty.IsVisible = !activeHas;
        HeroName.Text = activeHas ? activeSlot.DisplayName : "Скин не выбран";
        HeroCaption.Text = activeHas
            ? $"{activeSlot.ModelText} · {activeSlot.Source}"
            : "Загрузите PNG или скачайте скин по нику.";
        HeroSourceText.Text = activeHas ? $"Источник: {activeSlot.Source}" : "Источник: —";
        HeroAddedPill.IsVisible = activeHas;
        HeroAddedText.Text = activeHas ? activeSlot.AddedText : string.Empty;
        HeroUploadButton.Tag = activeIndex.ToString();
        HeroDeleteButton.Tag = activeIndex.ToString();
        HeroDeleteButton.IsVisible = activeHas;
        ClassicChip.Classes.Set("active", activeHas && !activeSlim);
        SlimChip.Classes.Set("active", activeHas && activeSlim);
        ClassicChip.IsEnabled = activeHas;
        SlimChip.IsEnabled = activeHas;

        // Плащ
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
        var capeVisible = hasCape && capePreview is not null;
        CapeEmpty.IsVisible = !capeVisible;
        CapePreview.Source = capePreview;
        CapePreview.IsVisible = capeVisible;
        CapeNameText.Text = hasCape ? (string.IsNullOrWhiteSpace(state.CapeName) ? "Плащ" : state.CapeName) : "Плащ не выбран";
        CapeHintText.Text = hasCape
            ? state.CapeMetaText
            : "PNG-плащ 64×32 или 22×17 — появится на персонаже.";
        DeleteCapeButton.IsVisible = hasCape;
        ShowCapeCheck.IsEnabled = capeVisible;
        ShowCapeCheck.IsChecked = capeVisible && _showCape;
        HeroAvatar.Cape = capePreview;
        HeroAvatar.ShowCape = capeVisible && _showCape;

        // Аккаунт
        var account = _services.Accounts.Active;
        var accent = this.FindResource("AccentBrush") as IBrush ?? Brushes.SeaGreen;
        AccountBadgeText.Text = account?.Initial ?? "?";
        AccountBadge.Background = account?.AvatarBrush ?? accent;
        AccountTitleText.Text = account is null ? "Офлайн-профиль" : $"{account.KindText} · {account.Name}";
        var isMs = account?.Kind == AccountKind.Microsoft;
        MsSendButton.IsVisible = isMs;
        MsSendText.Text = "Отправить в Microsoft";
        MsSendButton.IsEnabled = isMs && activeHas;
        AccountHintText.Text = account?.Kind switch
        {
            AccountKind.Microsoft => "Вход Microsoft. Скин можно отправить в профиль кнопкой сверху; плащ — на вкладке «Аккаунты».",
            AccountKind.ElyBy => "Вход Ely.by. Скин и плащ для игры меняются на ely.by; локальные слоты — для предпросмотра.",
            _ => "Офлайн-профиль: скин и плащ хранятся локально. Чтобы их видели другие, войдите через Ely.by или Microsoft."
        };
    }

    private static int? SlotIndex(object? sender)
    {
        if (sender is Control { Tag: string tag } && int.TryParse(tag, out var index)) return index;
        return null;
    }

    private async void PickSkin_Click(object? sender, RoutedEventArgs e)
    {
        var index = SlotIndex(sender);
        if (index is null) return;
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = $"Выберите PNG-скин для слота {index.Value + 1}",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("PNG-скин") { Patterns = new[] { "*.png" } } }
        });
        var path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            var info = await _services.Profile.ImportSkinAsync(path, index.Value, "Импорт");
            _services.Ui.ShowToast("Скин загружен",
                $"Слот {index.Value + 1} · {info.Width}×{info.Height} · {(info.IsSlim ? "Slim" : "Classic")}",
                ToastKind.Success);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось загрузить скин", ex.Message, ToastKind.Error);
        }
        RefreshAll();
    }

    private async void Slim_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not ToggleSwitch { Tag: string tag } box || !int.TryParse(tag, out var index)) return;
        await SetSlimAsync(index, box.IsChecked == true);
    }

    private async void HeroClassic_Click(object? sender, RoutedEventArgs e) => await SetSlimAsync(_services.Profile.ActiveSlotIndex, false);

    private async void HeroSlim_Click(object? sender, RoutedEventArgs e) => await SetSlimAsync(_services.Profile.ActiveSlotIndex, true);

    private async Task SetSlimAsync(int index, bool slim)
    {
        if (!_services.Profile.Slot(index).HasSkin)
        {
            RefreshAll();
            return;
        }
        try
        {
            await _services.Profile.SetSlimAsync(index, slim);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось изменить модель", ex.Message, ToastKind.Error);
        }
        RefreshAll();
    }

    private void ShowCape_Click(object? sender, RoutedEventArgs e)
    {
        _showCape = ShowCapeCheck.IsChecked == true;
        RefreshAll();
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
        RefreshAll();
    }

    private async void DeleteSlot_Click(object? sender, RoutedEventArgs e)
    {
        var index = SlotIndex(sender);
        if (index is null) return;
        var slot = _services.Profile.Slot(index.Value);
        if (!slot.HasSkin) return;
        var ok = await _services.Ui.ConfirmAsync("Удалить скин из слота?",
            $"«{slot.DisplayName}» будет удалён из локальной библиотеки.", "Удалить");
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
        RefreshAll();
    }

    private async void Download_Click(object? sender, RoutedEventArgs e)
    {
        var nick = NickBox.Text?.Trim() ?? string.Empty;
        if (!ProfileService.IsValidNickname(nick))
        {
            _services.Ui.ShowToast("Проверьте ник", "Ник 3–16 символов: латиница, цифры и «_».", ToastKind.Warning);
            NickBox.Focus();
            return;
        }
        var target = _services.Profile.ActiveSlotIndex;
        for (var i = 0; i < 2; i++)
        {
            if (!_services.Profile.Slot(i).HasSkin) { target = i; break; }
        }
        try
        {
            var result = await _services.Profile.DownloadSkinAsync(nick, target);
            NickBox.Text = string.Empty;
            _services.Ui.ShowToast("Скин загружен", $"{result.ResolvedName} → слот {result.SlotIndex + 1}", ToastKind.Success);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось скачать скин", ex.Message, ToastKind.Error);
        }
        RefreshAll();
    }

    private async void PickCape_Click(object? sender, RoutedEventArgs e)
    {
        var storage = TopLevel.GetTopLevel(this)?.StorageProvider;
        if (storage is null) return;
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Выберите PNG-плащ",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("PNG-плащ") { Patterns = new[] { "*.png" } } }
        });
        var path = files.Count > 0 ? files[0].TryGetLocalPath() : null;
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            await _services.Profile.ImportCapeAsync(path, "Импорт");
            _showCape = true;
            _services.Ui.ShowToast("Плащ загружен", "Плащ появится в превью персонажа.", ToastKind.Success);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось загрузить плащ", ex.Message, ToastKind.Error);
        }
        RefreshAll();
    }

    private async void DeleteCape_Click(object? sender, RoutedEventArgs e)
    {
        var ok = await _services.Ui.ConfirmAsync("Удалить плащ?", "Локальный плащ будет удалён из библиотеки лаунчера.", "Удалить");
        if (!ok) return;
        try
        {
            await _services.Profile.DeleteCapeAsync();
            _services.Ui.ShowToast("Плащ удалён", "Локальный плащ удалён.", ToastKind.Success);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось удалить плащ", ex.Message, ToastKind.Error);
        }
        RefreshAll();
    }

    private async void SendMs_Click(object? sender, RoutedEventArgs e)
    {
        var account = _services.Accounts.Active;
        if (account is null || account.Kind != AccountKind.Microsoft)
        {
            _services.Ui.ShowToast("Нужен вход Microsoft", "Войдите в аккаунт Microsoft на вкладке «Аккаунты».", ToastKind.Warning);
            _services.Ui.Navigate("accounts");
            return;
        }
        var slot = _services.Profile.ActiveSlot;
        if (slot is null || !slot.HasSkin)
        {
            _services.Ui.ShowToast("Нет активного скина", "Загрузите скин в слот и активируйте его.", ToastKind.Warning);
            return;
        }
        MsSendButton.IsEnabled = false;
        try
        {
            var path = slot.FilePath;
            if (string.IsNullOrWhiteSpace(path)) return;
            var bytes = await File.ReadAllBytesAsync(path);
            await _services.Accounts.UploadMicrosoftSkinAsync(account, bytes, slot.IsSlim);
            _services.Ui.ShowToast("Скин отправлен", "Он появится в профиле Minecraft в течение пары минут.", ToastKind.Success);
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
