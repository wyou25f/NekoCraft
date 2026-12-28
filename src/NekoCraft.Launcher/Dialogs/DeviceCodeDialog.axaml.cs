using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using NekoCraft.Launcher.Controls;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Dialogs;

public partial class DeviceCodeDialog : ModalDialog
{
    private readonly AppServices _services;
    private readonly MicrosoftDeviceCode _code;
    private readonly CancellationTokenSource _cts = new();
    private bool _preview;

    public Account? Result { get; private set; }

    public DeviceCodeDialog() : this(App.Services, new MicrosoftDeviceCode("", "", "", "", 0, 5, "")) { }

    public DeviceCodeDialog(AppServices services, MicrosoftDeviceCode code)
    {
        _services = services;
        _code = code;
        InitializeComponent();
        CodeText.Text = code.UserCode;
        var link = string.IsNullOrWhiteSpace(code.VerificationUriComplete) ? code.VerificationUri : code.VerificationUriComplete;
        LinkButton.Tag = link;
        var linkText = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(link) ? "Открыть страницу входа Microsoft" : link,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxLines = 1
        };
        // Белый текст и иконка на акцентной кнопке.
        linkText.Foreground = Brushes.White;
        var linkIcon = new Icon { Glyph = "external-link", Width = 15, Height = 15, Foreground = Brushes.White };
        var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center };
        row.Children.Add(linkIcon);
        row.Children.Add(linkText);
        LinkButton.Content = row;
    }

    public static async Task<Account?> ShowAsync(Window owner, AppServices services, MicrosoftDeviceCode code)
    {
        var dialog = new DeviceCodeDialog(services, code);
        await ModalDialog.ShowAsync(owner, dialog);
        return dialog.Result;
    }

    protected override void OnShown()
    {
        if (!_preview) _ = PollAsync();
    }

    protected override void OnClosed()
    {
        try { _cts.Cancel(); } catch { /* ignored */ }
    }

    /// <summary>Режим скриншотов: не запускает опрос Microsoft.</summary>
    internal void EnablePreview() => _preview = true;

    internal Task PreviewSuccessAsync(Account account) => ShowSuccessAsync(account, hold: false);

    private async Task PollAsync()
    {
        try
        {
            var account = await _services.Accounts.SignInMicrosoftAsync(
                _code,
                text => Dispatcher.UIThread.Post(() => { if (text.Length > 0) StatusText.Text = text; }),
                _cts.Token);
            Result = account;
            Dispatcher.UIThread.Post(async () =>
            {
                await ShowSuccessAsync(account);
                Close();
            });
        }
        catch (OperationCanceledException)
        {
            Dispatcher.UIThread.Post(Close);
        }
        catch (Exception ex)
        {
            Dispatcher.UIThread.Post(() =>
            {
                IdlePanel.IsVisible = true;
                StatusText.Text = "Не удалось завершить вход.";
                StatusIcon.Glyph = "circle-alert";
                ErrorText.Text = ex.Message;
                ErrorBox.IsVisible = true;
            });
        }
    }

    private async Task ShowSuccessAsync(Account account, bool hold = true)
    {
        IdlePanel.IsVisible = false;
        FooterPanel.IsVisible = false;
        SuccessPanel.IsVisible = true;
        SuccessName.Text = account.Name;
        SuccessKind.Text = account.KindBadge;
        SuccessInitial.Text = account.Initial;
        var tile = account.AvatarBrush;
        SuccessInitialTile.Background = tile;
        SuccessAvatarTile.Background = tile;
        try
        {
            var id = Uri.EscapeDataString(account.Uuid);
            var urls = new[]
            {
                $"https://mc-heads.net/avatar/{id}/64",
                $"https://crafatar.com/avatars/{id}?size=64&overlay"
            };
            foreach (var url in urls)
            {
                var bitmap = await _services.Images.GetAsync(url, 128);
                if (bitmap is null) continue;
                SuccessAvatarImage.Source = bitmap;
                SuccessInitial.IsVisible = false;
                break;
            }
        }
        catch { /* без аватарки покажем букву */ }
        if (hold && SuccessPanel.IsVisible)
        {
            try { await Task.Delay(1100, _cts.Token); } catch { /* ignored */ }
        }
    }

    private async void Copy_Click(object? sender, RoutedEventArgs e)
    {
        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is not null) await clipboard.SetTextAsync(_code.UserCode);
            StatusText.Text = "Код скопирован в буфер обмена.";
            StatusIcon.Glyph = "circle-check";
        }
        catch { /* ignored */ }
    }

    private void OpenLink_Click(object? sender, RoutedEventArgs e)
    {
        if (LinkButton.Tag is string url) UIService.OpenUrl(url);
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();
}
