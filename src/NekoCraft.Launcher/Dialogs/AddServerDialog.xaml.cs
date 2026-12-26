using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Dialogs;

public partial class AddServerDialog : Controls.DialogBase
{
    private readonly AppServices _services;
    private CancellationTokenSource? _pingCts;
    private bool _pinging;

    public AddServerDialog(AppServices services)
    {
        _services = services;
        InitializeComponent();
        Loaded += (_, _) => NameBox.Focus();
        Unloaded += (_, _) => _pingCts?.Cancel();
    }

    public ServerEntry? Server { get; private set; }

    public override bool CloseOnScrimClick => false;

    private void AddressBox_TextChanged(object sender, TextChangedEventArgs e)
        => ErrorText.Visibility = Visibility.Collapsed;

    private async void TestServer_Click(object sender, RoutedEventArgs e)
    {
        if (_pinging) return;
        var address = NormalizeAddress(AddressBox.Text);
        if (string.IsNullOrWhiteSpace(address))
        {
            ShowError("Введите адрес сервера, например play.example.net:25565.");
            return;
        }

        _pingCts?.Cancel();
        _pingCts?.Dispose();
        var cts = new CancellationTokenSource(TimeSpan.FromSeconds(9));
        _pingCts = cts;
        _pinging = true;
        TestButton.IsEnabled = false;
        CheckPanel.Visibility = Visibility.Visible;
        SetPingState("Проверяем сервер…", "Устанавливаем соединение по протоколу Minecraft.",
            "WarningBrush", "WarningSoftBrush", "IconRefresh");

        try
        {
            var status = await _services.Ping.PingAsync(address, cts.Token);
            if (cts.IsCancellationRequested || IsFinished) return;
            if (status.State == ServerState.Online)
            {
                var motd = string.IsNullOrWhiteSpace(status.Motd) ? "Сервер ответил." : status.Motd;
                SetPingState($"Онлайн · {status.PlayersText}", $"{status.LatencyText} · {motd}",
                    "SuccessBrush", "SuccessSoftBrush", "IconCheckCircle");
            }
            else
            {
                SetPingState("Сервер не ответил",
                    string.IsNullOrWhiteSpace(status.Motd) ? "Проверьте адрес и порт." : status.Motd,
                    "DangerBrush", "DangerSoftBrush", "IconWarning");
            }
        }
        catch (OperationCanceledException)
        {
            /* диалог закрыт или время вышло */
        }
        catch (Exception ex)
        {
            if (IsFinished) return;
            SetPingState("Не удалось проверить сервер", Fmt.WithoutCodes(ex.Message),
                "DangerBrush", "DangerSoftBrush", "IconWarning");
        }
        finally
        {
            if (ReferenceEquals(_pingCts, cts))
            {
                _pinging = false;
                TestButton.IsEnabled = true;
            }
        }
    }

    private void SetPingState(string title, string detail, string brushKey, string softKey, string iconKey)
    {
        CheckTitle.Text = title;
        CheckDetail.Text = detail;
        var brush = (Brush)FindResource(brushKey);
        CheckTitle.Foreground = brush;
        CheckIcon.Fill = brush;
        CheckIcon.Data = (Geometry)FindResource(iconKey);
        CheckIconBox.Background = (Brush)FindResource(softKey);
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var address = NormalizeAddress(AddressBox.Text);
        if (string.IsNullOrWhiteSpace(address))
        {
            ShowError("Введите адрес сервера, например play.example.net:25565.");
            return;
        }

        if (address.Contains(' '))
        {
            ShowError("Адрес не должен содержать пробелы.");
            return;
        }

        if (_services.Servers.Servers.Any(s => string.Equals(s.Address, address, StringComparison.OrdinalIgnoreCase)))
        {
            ShowError("Этот сервер уже есть в списке.");
            return;
        }

        var name = NameBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(name))
            name = address.Split(':')[0];

        Server = new ServerEntry
        {
            Name = name.Length > 32 ? name[..32] : name,
            Address = address
        };
        Finish(true);
    }

    private static string NormalizeAddress(string raw)
    {
        var value = (raw ?? string.Empty).Trim();
        if (value.StartsWith("minecraft://", StringComparison.OrdinalIgnoreCase))
            value = value["minecraft://".Length..];
        return value.Trim().TrimEnd('/').Trim();
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Finish(false);

    private void Close_Click(object sender, RoutedEventArgs e) => Finish(false);
}
