using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Controls;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Dialogs;

public partial class ElyByLoginDialog : ModalDialog
{
    public const string RegisterUrl = "https://account.ely.by/register";

    private readonly AppServices _services;
    private readonly CancellationTokenSource _cts = new();
    private bool _busy;

    public Account? Result { get; private set; }

    public ElyByLoginDialog() : this(App.Services, string.Empty) { }

    public ElyByLoginDialog(AppServices services, string initialLogin)
    {
        _services = services;
        InitializeComponent();
        LoginBox.Text = initialLogin;
    }

    public static async Task<Account?> ShowAsync(Window owner, AppServices services, string initialLogin = "")
    {
        var dialog = new ElyByLoginDialog(services, initialLogin);
        await ModalDialog.ShowAsync(owner, dialog);
        return dialog.Result;
    }

    protected override void OnShown()
    {
        if (string.IsNullOrWhiteSpace(LoginBox.Text)) LoginBox.Focus();
        else PasswordBox.Focus();
    }

    protected override void OnClosed()
    {
        try { _cts.Cancel(); } catch { /* ignored */ }
    }

    private void Input_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        _ = LoginAsync();
    }

    private void Login_Click(object? sender, RoutedEventArgs e) => _ = LoginAsync();

    private async Task LoginAsync()
    {
        if (_busy) return;
        var login = LoginBox.Text?.Trim() ?? string.Empty;
        var password = PasswordBox.Text ?? string.Empty;
        if (login.Length == 0) { ShowError("Введите логин или e-mail от Ely.by."); LoginBox.Focus(); return; }
        if (password.Length == 0) { ShowError("Введите пароль от Ely.by."); PasswordBox.Focus(); return; }

        SetBusy(true, "Проверяем данные на Ely.by…");
        try
        {
            var account = await _services.Accounts.SignInElyByAsync(login, password, _cts.Token);
            Result = account;
            Close();
        }
        catch (OperationCanceledException)
        {
            if (!_cts.IsCancellationRequested) ShowError("Сервер Ely.by не ответил вовремя. Попробуйте ещё раз.");
        }
        catch (Exception ex)
        {
            ShowError(ex.Message);
        }
        finally
        {
            if (!_cts.IsCancellationRequested) SetBusy(false, string.Empty);
        }
    }

    private void SetBusy(bool busy, string status)
    {
        _busy = busy;
        LoginBox.IsEnabled = !busy;
        PasswordBox.IsEnabled = !busy;
        LoginButton.IsEnabled = !busy;
        RegisterButton.IsEnabled = !busy;
        LoginButton.Content = busy ? "Входим…" : "Войти";
        if (busy) { ErrorText.IsVisible = false; ErrorBox.IsVisible = false; }
        StatusText.Text = status;
        StatusText.IsVisible = !string.IsNullOrWhiteSpace(status);
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.IsVisible = true;
        ErrorBox.IsVisible = true;
        StatusText.IsVisible = false;
    }

    private void TogglePassword_Click(object? sender, RoutedEventArgs e)
    {
        var reveal = PasswordBox.PasswordChar != '\0';
        PasswordBox.PasswordChar = reveal ? '\0' : '●';
        EyeIcon.Glyph = reveal ? "eye-off" : "eye";
        ToolTip.SetTip(TogglePasswordButton, reveal ? "Скрыть пароль" : "Показать пароль");
    }

    private void Register_Click(object? sender, RoutedEventArgs e)
    {
        UIService.OpenUrl(RegisterUrl);
        StatusText.Text = "Открыли регистрацию Ely.by в браузере. После создания аккаунта вернитесь и войдите здесь.";
        StatusText.IsVisible = true;
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    private void Window_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }
}
