using System.Windows;
using System.Windows.Controls;
using NekoCraft.Launcher.Controls;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Dialogs;

/// <summary>Диалог NekoID: вход по паролю или регистрация нового NekoID.</summary>
public partial class NekoIdDialog : DialogBase
{
    public bool IsRegister { get; private set; }
    public string Id => (IsRegister ? RegIdBox.Text : LoginIdBox.Text).Trim();
    public string Password => IsRegister ? RegPassBox.Password : LoginPassBox.Password;
    public string Mode
    {
        get
        {
            if (RegModeBox.SelectedItem is ComboBoxItem { Tag: string tag }) return tag;
            return "offline";
        }
    }
    public string Nick => RegNickBox.Text.Trim();

    public NekoIdDialog(bool startRegister = false)
    {
        InitializeComponent();
        ApplyMode(startRegister);
        Loaded += (_, _) =>
        {
            if (IsRegister) RegIdBox.Focus();
            else LoginIdBox.Focus();
        };
    }

    private void ApplyMode(bool register)
    {
        IsRegister = register;
        LoginPanel.Visibility = register ? Visibility.Collapsed : Visibility.Visible;
        RegisterPanel.Visibility = register ? Visibility.Visible : Visibility.Collapsed;
        LoginTab.Style = (Style)FindResource(register ? "TonalButtonStyle" : "AccentButtonStyle");
        RegisterTab.Style = (Style)FindResource(register ? "AccentButtonStyle" : "TonalButtonStyle");
        TitleText.Text = register ? "Регистрация NekoID" : "Вход по NekoID";
        SubtitleText.Text = register
            ? "NekoID, пароль и режим. Пароль хранится только как PBKDF2-хэш в облаке wyou25f/NekoID (или локально, пока облако не подключено)."
            : "Введите NekoID и пароль. Или закройте окно и войдите через GitHub / Microsoft.";
        OkText.Text = register ? "Создать NekoID" : "Войти";
        ErrorText.Visibility = Visibility.Collapsed;
    }

    private void LoginTab_Click(object sender, RoutedEventArgs e) => ApplyMode(false);
    private void RegisterTab_Click(object sender, RoutedEventArgs e) => ApplyMode(true);

    private void Cancel_Click(object sender, RoutedEventArgs e) => Cancel();

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var error = Validate();
        if (error is not null)
        {
            ErrorText.Text = error;
            ErrorText.Visibility = Visibility.Visible;
            return;
        }
        Finish(true);
    }

    private string? Validate()
    {
        if (!IsRegister)
        {
            if (LoginIdBox.Text.Trim().Length == 0) return "Введите NekoID.";
            if (LoginPassBox.Password.Length == 0) return "Введите пароль NekoID.";
            return null;
        }

        if (!NekoIdService.IsValidId(RegIdBox.Text.Trim()))
            return "NekoID: 3–16 символов — латиница, цифры и подчёркивание.";
        if (RegPassBox.Password.Length < 6)
            return "Пароль должен быть не короче 6 символов.";
        if (RegPassBox.Password != RegPass2Box.Password)
            return "Пароли не совпадают.";
        var nick = RegNickBox.Text.Trim();
        if (nick.Length > 0 && !ProfileService.IsValidNickname(nick))
            return "Ник Minecraft: 3–16 символов — латиница, цифры и подчёркивание.";
        return null;
    }
}
