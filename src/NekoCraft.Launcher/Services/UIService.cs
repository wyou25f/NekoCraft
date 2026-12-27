using System.Diagnostics;
using Avalonia.Threading;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

/// <summary>UI-фасад: сервисы не знают о конкретных окнах, а лишь поднимают события.</summary>
public sealed class UIService
{
    public string? CurrentPageKey { get; set; }

    public event Action<string>? NavigateRequested;
    public event Action<string?>? OpenElyRequested;
    public event Action<GameInstance?>? ShowConsoleRequested;
    public event Action<string, string, ToastKind>? ToastRequested;
    public event Action? MinimizeRequested;

    public Func<string, string, string, bool, Task<bool>>? ConfirmHandler { get; set; }

    public void Navigate(string key)
    {
        CurrentPageKey = key;
        NavigateRequested?.Invoke(key);
    }

    public void OpenEly(string? url = null) => OpenElyRequested?.Invoke(url);

    public void ShowConsole(GameInstance? instance) => ShowConsoleRequested?.Invoke(instance);

    public void CloseDialog() { }

    public void ShowToast(string title, string message, ToastKind kind = ToastKind.Info)
        => ToastRequested?.Invoke(title, message, kind);

    public Task<bool> ConfirmAsync(string title, string message, string confirmText = "Продолжить", bool danger = true)
        => ConfirmHandler?.Invoke(title, message, confirmText, danger) ?? Task.FromResult(false);

    public void Minimize() => MinimizeRequested?.Invoke();

    public void Post(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) action();
        else Dispatcher.UIThread.Post(action);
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
