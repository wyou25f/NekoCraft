using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

public sealed class UIService
{
    private MainWindow? _window;

    public void Attach(MainWindow window) => _window = window;

    public void Navigate(string key) => _window?.NavigateTo(key);

    public void ShowConsole(GameInstance? instance) => _window?.ShowConsole(instance);

    public void ShowDialog(UserControl content, double width = 620)
        => _window?.ShowDialogContent(content, width);

    public void CloseDialog() => _window?.CloseDialog();

    public string? CurrentPageKey => _window?.CurrentPageKey;

    public void ShowToast(string title, string message, ToastKind kind = ToastKind.Info)
        => _window?.ShowToast(title, message, kind);

    public Task<bool> ConfirmAsync(string title, string message, string confirmText = "Удалить", bool danger = true)
        => _window?.ShowConfirmAsync(title, message, confirmText, danger) ?? Task.FromResult(false);

    public void Minimize() { if (_window is not null) _window.WindowState = WindowState.Minimized; }

    public void Post(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) action();
        else dispatcher.BeginInvoke(action);
    }

    public static void OpenUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { /* ignored */ }
    }

    public static void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch { /* ignored */ }
    }
}
