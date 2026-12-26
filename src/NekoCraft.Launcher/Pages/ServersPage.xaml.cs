using System.Windows;
using System.Windows.Controls;
using NekoCraft.Launcher.Dialogs;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Pages;

public partial class ServersPage : UserControl
{
    private readonly AppServices _services;
    private bool _loaded;
    private bool _refreshing;

    public ServersPage(AppServices services)
    {
        _services = services;
        InitializeComponent();
        ServersList.ItemsSource = _services.Servers.Servers;
        _services.Servers.Servers.CollectionChanged += (_, _) => UpdateCounts();
        Loaded += OnLoaded;
        UpdateCounts();
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (_loaded) return;
        _loaded = true;
        await RefreshAllAsync();
    }

    private void UpdateCounts()
    {
        var count = _services.Servers.Servers.Count;
        ServersCountText.Text = count switch
        {
            0 => "Список серверов пуст",
            1 => "1 сервер в списке",
            >= 2 and <= 4 => $"{count} сервера в списке",
            _ => $"{count} серверов в списке"
        };
        var empty = count == 0;
        EmptyPanel.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        ServersList.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task RefreshAllAsync()
    {
        if (_refreshing) return;
        _refreshing = true;
        RefreshAllButton.IsEnabled = false;
        try
        {
            var tasks = _services.Servers.Servers.ToList().Select(server => PingOneAsync(server));
            await Task.WhenAll(tasks);
        }
        finally
        {
            _refreshing = false;
            RefreshAllButton.IsEnabled = true;
        }
    }

    private async Task PingOneAsync(ServerEntry server)
    {
        server.Status.State = ServerState.Pinging;
        try
        {
            var status = await _services.Ping.PingAsync(server.Address);
            await Dispatcher.InvokeAsync(() => server.Status = status);
        }
        catch (Exception ex)
        {
            await Dispatcher.InvokeAsync(() =>
            {
                server.Status.State = ServerState.Offline;
                server.Status.Motd = "Не удалось проверить сервер: " + Fmt.WithoutCodes(ex.Message);
            });
        }
    }

    private async void RefreshAll_Click(object sender, RoutedEventArgs e) => await RefreshAllAsync();

    private async void RefreshOne_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ServerEntry server }) return;
        await PingOneAsync(server);
    }

    private void AddServer_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new AddServerDialog(_services);
        dialog.Completed += async (_, added) =>
        {
            if (!added || dialog.Server is null) return;
            try
            {
                await _services.Servers.AddAsync(dialog.Server);
                UpdateCounts();
                _services.Ui.ShowToast("Сервер добавлен", $"{dialog.Server.Name} · {dialog.Server.Address}", ToastKind.Success);
                _ = PingOneAsync(dialog.Server);
            }
            catch (Exception ex)
            {
                _services.Ui.ShowToast("Не удалось добавить сервер", ex.Message, ToastKind.Error);
            }
        };
        _services.Ui.ShowDialog(dialog, 520);
    }

    private void PlayServer_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ServerEntry server }) return;
        if (_services.Instances.Selected is null)
        {
            _services.Ui.ShowToast("Нет выбранной сборки", "Выберите сборку, с которой хотите зайти на сервер.", ToastKind.Warning);
            _services.Ui.Navigate("instances");
            return;
        }

        _ = _services.Launcher.PlayAsync(_services.Instances.Selected, server.Address);
    }

    private async void DeleteServer_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: ServerEntry server }) return;
        var ok = await _services.Ui.ConfirmAsync(
            $"Удалить «{server.Name}»?",
            "Сервер исчезнет из списка. Вы всегда можете добавить его снова.",
            "Удалить");
        if (!ok) return;
        try
        {
            await _services.Servers.RemoveAsync(server);
            UpdateCounts();
            _services.Ui.ShowToast("Сервер удалён", server.Name, ToastKind.Info);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось удалить сервер", ex.Message, ToastKind.Error);
        }
    }
}
