using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Views;

public partial class ServersPage : UserControl, IPage
{
    private readonly AppServices _services;
    private readonly HashSet<string> _pinging = new();

    public ServersPage() : this(App.Services) { }

    public ServersPage(AppServices services)
    {
        _services = services;
        InitializeComponent();
        ServersList.ItemsSource = services.Servers.Servers;
        services.Servers.Servers.CollectionChanged += OnServersChanged;
        UpdateEmpty();
        UpdateSummary();
    }

    private void OnServersChanged(object? sender, NotifyCollectionChangedEventArgs e)
        => Dispatcher.UIThread.Post(() => { UpdateEmpty(); UpdateSummary(); });

    private void UpdateEmpty() => EmptyCard.IsVisible = _services.Servers.Servers.Count == 0;

    private void UpdateSummary()
    {
        if (SummaryTotalText is null) return;
        var servers = _services.Servers.Servers;
        var total = servers.Count;
        var online = servers.Count(s => s.Status.State == ServerState.Online);
        var pings = servers.Where(s => s.Status.State == ServerState.Online).Select(s => s.Status.Latency).ToList();
        SummaryTotalText.Text = $"Серверов: {total}";
        SummaryOnlineText.Text = $"Онлайн: {online} из {total}";
        SummaryPingText.Text = pings.Count > 0 ? $"Средний пинг: {(int)Math.Round(pings.Average())} мс" : "Средний пинг: —";
        if (SummaryDot is not null)
            SummaryDot.Fill = online > 0
                ? new SolidColorBrush(Color.Parse("#4BE3B0"))
                : new SolidColorBrush(Color.Parse("#8B93A1"));
    }

    public Task OnActivatedAsync()
    {
        UpdateEmpty();
        UpdateSummary();
        foreach (var server in _services.Servers.Servers.ToList())
        {
            if (server.Status.State is ServerState.Unknown or ServerState.Offline)
                _ = PingAsync(server);
        }
        return Task.CompletedTask;
    }

    private async Task PingAsync(ServerEntry server)
    {
        if (!_pinging.Add(server.Id)) return;
        try
        {
            server.Status = new ServerStatus { State = ServerState.Pinging, Motd = "Проверяем сервер…" };
            ServerStatus status;
            try
            {
                status = await _services.Ping.PingAsync(server.Address);
            }
            catch (Exception ex)
            {
                status = new ServerStatus { State = ServerState.Offline, Error = ex.Message, Motd = "Сервер не ответил." };
            }
            server.Status = status;
        }
        finally
        {
            _pinging.Remove(server.Id);
            Dispatcher.UIThread.Post(UpdateSummary);
        }
    }

    private async void Add_Click(object? sender, RoutedEventArgs e) => await AddAsync();

    private async void AddressBox_KeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { e.Handled = true; await AddAsync(); }
    }

    private async Task AddAsync()
    {
        var address = AddressBox.Text?.Trim() ?? string.Empty;
        if (address.Length == 0 || address.Any(char.IsWhiteSpace))
        {
            _services.Ui.ShowToast("Проверьте адрес", "Адрес сервера не должен быть пустым и содержать пробелы. Пример: play.example.net", ToastKind.Warning);
            AddressBox.Focus();
            return;
        }
        if (_services.Servers.Servers.Any(s => string.Equals(s.Address, address, StringComparison.OrdinalIgnoreCase)))
        {
            _services.Ui.ShowToast("Сервер уже есть", address, ToastKind.Warning);
            return;
        }
        var name = NameBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(name)) name = address.Split(':')[0];
        var entry = new ServerEntry { Name = name, Address = address };
        try
        {
            await _services.Servers.AddAsync(entry);
            NameBox.Text = string.Empty;
            AddressBox.Text = string.Empty;
            _services.Ui.ShowToast("Сервер добавлен", $"{entry.Name} · {entry.Address}", ToastKind.Success);
            _ = PingAsync(entry);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось добавить сервер", ex.Message, ToastKind.Error);
        }
    }

    private void Refresh_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ServerEntry server }) _ = PingAsync(server);
    }

    private async void CopyAddress_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ServerEntry server }) return;
        try
        {
            var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
            if (clipboard is not null) await clipboard.SetTextAsync(server.Address);
            _services.Ui.ShowToast("IP скопирован", server.Address, ToastKind.Success);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось скопировать", ex.Message, ToastKind.Error);
        }
    }

    private void Join_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ServerEntry server }) return;
        _ = _services.Launcher.PlaySelectedAsync(server.Address);
    }

    private async void Delete_Click(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: ServerEntry server }) return;
        var ok = await _services.Ui.ConfirmAsync("Удалить сервер?", $"«{server.Name}» ({server.Address}) исчезнет из списка серверов.", "Удалить");
        if (!ok) return;
        try
        {
            await _services.Servers.RemoveAsync(server);
            _services.Ui.ShowToast("Сервер удалён", server.Name, ToastKind.Success);
        }
        catch (Exception ex)
        {
            _services.Ui.ShowToast("Не удалось удалить сервер", ex.Message, ToastKind.Error);
        }
    }
}
