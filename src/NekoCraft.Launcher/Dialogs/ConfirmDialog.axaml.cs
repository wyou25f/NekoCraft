using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using NekoCraft.Launcher.Controls;

namespace NekoCraft.Launcher.Dialogs;

public partial class ConfirmDialog : ModalDialog
{
    public bool Result { get; private set; }

    public ConfirmDialog()
    {
        InitializeComponent();
    }

    public static async Task<bool> ShowAsync(Window owner, string title, string message, string confirmText, bool danger)
    {
        var dialog = new ConfirmDialog { Title = title };
        dialog.TitleText.Text = title;
        dialog.MessageText.Text = message;
        dialog.ConfirmButton.Content = confirmText;
        if (danger)
        {
            dialog.ConfirmButton.Classes.Add("danger");
        }
        else
        {
            dialog.ConfirmButton.Classes.Add("primary");
            dialog.IconGlyph.Glyph = "info";
            dialog.IconGlyph.Foreground = Application.Current?.FindResource("AmberBrush") as IBrush ?? Brushes.Gold;
            dialog.IconChip.Background = Application.Current?.FindResource("AmberSoftBrush") as IBrush ?? Brushes.DarkGoldenrod;
        }
        await ModalDialog.ShowAsync(owner, dialog);
        return dialog.Result;
    }

    private void Confirm_Click(object? sender, RoutedEventArgs e)
    {
        Result = true;
        Close();
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Close();

    private void Window_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
        else if (e.Key == Key.Enter) { Result = true; Close(); e.Handled = true; }
    }
}
