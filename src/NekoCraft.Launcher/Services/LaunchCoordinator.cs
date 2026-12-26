using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

public sealed class LaunchCoordinator
{
    private readonly LaunchService _launch;
    private readonly InstanceService _instances;
    private readonly SettingsService _settings;
    private readonly DownloadManager _downloads;
    private readonly UIService _ui;

    public LaunchCoordinator(
        LaunchService launch,
        InstanceService instances,
        SettingsService settings,
        DownloadManager downloads,
        UIService ui)
    {
        _launch = launch;
        _instances = instances;
        _settings = settings;
        _downloads = downloads;
        _ui = ui;
        _launch.GameExited += (_, e) => _ui.Post(() =>
        {
            if (e.ExitCode == 0) return;
            var tail = string.IsNullOrWhiteSpace(e.Tail) ? "" : "\n" + e.Tail;
            _ui.ShowToast(
                "Minecraft закрылся с ошибкой",
                Trim($"Код выхода {e.ExitCode}. Лог: {e.LogPath}{tail}"),
                ToastKind.Error);
        });
    }

    public Task PlaySelectedAsync(string? serverAddress = null)
    {
        var instance = _instances.Selected;
        if (instance is null)
        {
            _ui.ShowToast("Нет инстанса", "Сначала создайте или выберите сборку.", ToastKind.Warning);
            _ui.Navigate("instances");
            return Task.CompletedTask;
        }
        return PlayAsync(instance, serverAddress);
    }

    public async Task PlayAsync(GameInstance instance, string? serverAddress = null)
    {
        if (_launch.IsGameRunning)
        {
            _ui.ShowToast("Minecraft уже запущен", "Закройте игру, прежде чем запускать ещё одну.", ToastKind.Warning);
            return;
        }
        if (_downloads.ActiveJob is { IsRunning: true })
        {
            _ui.ShowToast("Идёт загрузка", "Дождитесь завершения текущей загрузки или отмените её внизу окна.", ToastKind.Warning);
            return;
        }

        _instances.Selected = instance;
        try
        {
            if (_settings.Current.ShowConsoleOnLaunch) _ui.ShowConsole(instance);
            await _launch.LaunchAsync(instance, serverAddress);
            var where = string.IsNullOrWhiteSpace(serverAddress) ? string.Empty : $" · {serverAddress}";
            _ui.ShowToast("Minecraft запущен", $"{instance.Name}{where}", ToastKind.Success);
            if (_settings.Current.HideLauncherOnPlay) _ui.Minimize();
        }
        catch (OperationCanceledException)
        {
            _ui.ShowToast("Запуск отменён", "Подготовка Minecraft прервана.", ToastKind.Info);
        }
        catch (Exception ex)
        {
            _ui.ShowToast("Не удалось запустить Minecraft", Trim(ex.Message), ToastKind.Error);
        }
    }

    public async Task LaunchAndShowAsync(GameInstance instance, string? serverAddress = null)
        => await PlayAsync(instance, serverAddress);

    private static string Trim(string message)
    {
        message = message.Replace("\r", " ").Replace("\n", " ").Trim();
        return message.Length > 360 ? message[..357] + "…" : message;
    }
}
