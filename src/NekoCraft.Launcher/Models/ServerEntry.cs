using System.Text.Json.Serialization;
using Avalonia.Media;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Models;

public enum ServerState
{
    Unknown,
    Pinging,
    Online,
    Offline
}

public sealed class ServerEntry : ObservableModel
{
    private ServerStatus _status = new();

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public string Address { get; set; } = string.Empty;
    public DateTime AddedUtc { get; set; } = DateTime.UtcNow;

    [JsonIgnore]
    public ServerStatus Status
    {
        get => _status;
        set => Set(ref _status, value);
    }

    [JsonIgnore] public string Initial => string.IsNullOrEmpty(Name) ? "S" : Name[..1].ToUpperInvariant();
}

public sealed class ServerStatus : ObservableModel
{
    private ServerState _state = ServerState.Unknown;
    private string _motd = "Нажмите «Обновить», чтобы проверить сервер";
    private int _online;
    private int _max;
    private int _latency;
    private string _version = string.Empty;
    private string _error = string.Empty;
    private IImage? _favicon;

    public ServerState State
    {
        get => _state;
        set
        {
            if (Set(ref _state, value))
                Raise(nameof(IsOnline), nameof(IsPinging), nameof(StateText), nameof(StateBrushKey), nameof(StateBrush));
        }
    }

    public string Motd
    {
        get => _motd;
        set => Set(ref _motd, value);
    }

    public int Online
    {
        get => _online;
        set { if (Set(ref _online, value)) OnPropertyChanged(nameof(PlayersText)); }
    }

    public int Max
    {
        get => _max;
        set { if (Set(ref _max, value)) OnPropertyChanged(nameof(PlayersText)); }
    }

    public int Latency
    {
        get => _latency;
        set { if (Set(ref _latency, value)) Raise(nameof(LatencyText), nameof(LatencyLevel)); }
    }

    public string Version
    {
        get => _version;
        set => Set(ref _version, value);
    }

    public string Error
    {
        get => _error;
        set => Set(ref _error, value);
    }

    public IImage? Favicon
    {
        get => _favicon;
        set => Set(ref _favicon, value);
    }

    [JsonIgnore] public bool IsOnline => State == ServerState.Online;
    [JsonIgnore] public bool IsPinging => State == ServerState.Pinging;
    [JsonIgnore] public string PlayersText => State == ServerState.Online ? $"{Online} / {Max}" : "— / —";
    [JsonIgnore] public string LatencyText => State == ServerState.Online ? $"{Latency} мс" : "—";
    [JsonIgnore] public int LatencyLevel => State == ServerState.Online ? Latency < 80 ? 3 : Latency < 160 ? 2 : 1 : 0;
    [JsonIgnore] public string StateText => State switch
    {
        ServerState.Online => "Онлайн",
        ServerState.Pinging => "Проверяем…",
        ServerState.Offline => "Нет ответа",
        _ => "Не проверен"
    };
    [JsonIgnore] public string StateBrushKey => State switch
    {
        ServerState.Online => "SuccessBrush",
        ServerState.Pinging => "WarningBrush",
        ServerState.Offline => "DangerBrush",
        _ => "TextMutedBrush"
    };

    [JsonIgnore]
    public IBrush StateBrush => State switch
    {
        ServerState.Online => new SolidColorBrush(Color.Parse("#4BE3B0")),
        ServerState.Pinging => new SolidColorBrush(Color.Parse("#D99B26")),
        ServerState.Offline => new SolidColorBrush(Color.Parse("#E05A5A")),
        _ => new SolidColorBrush(Color.Parse("#8B93A1"))
    };

    public void RaiseStateBrush() => OnPropertyChanged(nameof(StateBrush));
}
