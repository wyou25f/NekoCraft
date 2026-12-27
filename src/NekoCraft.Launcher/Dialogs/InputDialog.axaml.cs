using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NekoCraft.Launcher.Controls;

namespace NekoCraft.Launcher.Dialogs;

public sealed record InputDialogOptions(
    string Title,
    string Subtitle = "",
    string Initial = "",
    string Placeholder = "",
    string Hint = "",
    string OkText = "ОК",
    int MaxLength = 64,
    Func<string, (bool Ok, string? Error)>? Validate = null,
    bool SelectAll = true);

public partial class InputDialog : DialogWindow
{
    private readonly InputDialogOptions _options;
    public string? Result { get; private set; }

    public InputDialog() : this(new InputDialogOptions("Ввод")) { }

    public InputDialog(InputDialogOptions options)
    {
        _options = options;
        InitializeComponent();
        Title = options.Title;
        TitleText.Text = options.Title;
        SubtitleText.Text = options.Subtitle;
        SubtitleText.IsVisible = !string.IsNullOrWhiteSpace(options.Subtitle);
        InputBox.Text = options.Initial;
        InputBox.Watermark = options.Placeholder;
        InputBox.MaxLength = Math.Max(1, options.MaxLength);
        HintText.Text = options.Hint;
        HintText.IsVisible = !string.IsNullOrWhiteSpace(options.Hint);
        OkButton.Content = options.OkText;
    }

    public static async Task<string?> ShowAsync(Window owner, InputDialogOptions options)
    {
        var dialog = new InputDialog(options) { Title = options.Title };
        await dialog.ShowDialog(owner);
        return dialog.Result;
    }

    private void Window_Opened(object? sender, EventArgs e)
    {
        InputBox.Focus();
        if (_options.SelectAll) InputBox.SelectAll();
    }

    private void Input_Changed(object? sender, TextChangedEventArgs e)
    {
        ErrorBox.IsVisible = false;
        ErrorText.IsVisible = false;
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    private void Ok_Click(object? sender, RoutedEventArgs e) => TryAccept();

    private void TryAccept()
    {
        var value = InputBox.Text?.Trim() ?? string.Empty;
        var (ok, error) = _options.Validate?.Invoke(value) ?? (!string.IsNullOrWhiteSpace(value), "Поле не может быть пустым.");
        if (!ok)
        {
            ErrorText.Text = error ?? "Проверьте введённые данные.";
            ErrorText.IsVisible = true;
            ErrorBox.IsVisible = true;
            InputBox.Focus();
            return;
        }
        Result = value;
        Close();
    }

    private void Window_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
        else if (e.Key == Key.Enter) { TryAccept(); e.Handled = true; }
    }
}
