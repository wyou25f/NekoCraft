using System.Windows;
using System.Windows.Controls;
using NekoCraft.Launcher.Controls;

namespace NekoCraft.Launcher.Dialogs;

/// <summary>Небольшой диалог ввода строки с проверкой (ник, название и т. п.).</summary>
public partial class PromptDialog : DialogBase
{
    private readonly Func<string, string?>? _validate;

    public string Value { get; private set; } = string.Empty;

    public PromptDialog(
        string title,
        string subtitle,
        string hint,
        string initial,
        string okText = "Продолжить",
        string placeholder = "",
        int maxLength = 16,
        Func<string, string?>? validate = null,
        string label = "ЗНАЧЕНИЕ")
    {
        InitializeComponent();
        TitleText.Text = title;
        SubtitleText.Text = subtitle;
        HintText.Text = hint;
        OkText.Text = okText;
        InputBox.Text = initial ?? string.Empty;
        InputBox.MaxLength = maxLength;
        InputBox.Tag = placeholder;
        _validate = validate;
        InputBox.TextChanged += (_, _) => Revalidate();
        Loaded += (_, _) =>
        {
            InputBox.Focus();
            InputBox.SelectAll();
            Revalidate();
        };
    }

    private string? Error()
    {
        var value = (InputBox.Text ?? string.Empty).Trim();
        if (value.Length == 0) return "Поле не может быть пустым.";
        return _validate?.Invoke(value);
    }

    private void Revalidate()
    {
        if (!IsLoaded) return;
        var error = Error();
        if (ErrorText is null || OkButton is null) return;
        ErrorText.Text = error ?? string.Empty;
        ErrorText.Visibility = string.IsNullOrEmpty(error) ? Visibility.Collapsed : Visibility.Visible;
        OkButton.IsEnabled = string.IsNullOrEmpty(error);
    }

    private void InputBox_TextChanged(object sender, TextChangedEventArgs e) => Revalidate();

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var error = Error();
        if (!string.IsNullOrEmpty(error))
        {
            Revalidate();
            return;
        }
        Value = (InputBox.Text ?? string.Empty).Trim();
        Finish(true);
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Cancel();
}
