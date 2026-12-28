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
                Raise(nameof(IsOnline), nameof(IsPinging), nameof(StateText), nameof(StateBrushKey), nameof(StateBrush), nameof(StateSoftBrush), nameof(StateBorderBrush));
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
        set { if (Set(ref _online, value)) Raise(nameof(PlayersText), nameof(PlayerPercent)); }
    }

    public int Max
    {
        get => _max;
        set { if (Set(ref _max, value)) Raise(nameof(PlayersText), nameof(PlayerPercent)); }
    }

    public int Latency
    {
        get => _latency;
        set { if (Set(ref _latency, value)) Raise(nameof(LatencyText), nameof(LatencyLevel), nameof(LatencyBrush), nameof(LatencySoftBrush), nameof(LatencyBorderBrush)); }
    }

    public string Version
    {
        get => _version;
        set { if (Set(ref _version, value)) Raise(nameof(HasVersion), nameof(VersionText)); }
    }

    public string Error
    {
        get => _error;
        set => Set(ref _error, value);
    }

    public IImage? Favicon
    {
        get => _favicon;
        set { if (Set(ref _favicon, value)) OnPropertyChanged(nameof(HasFavicon)); }
    }

    [JsonIgnore] public bool IsOnline => State == ServerState.Online;
    [JsonIgnore] public bool IsPinging => State == ServerState.Pinging;
    [JsonIgnore] public string PlayersText => State == ServerState.Online ? $"{Online}/{Max}" : "—/—";
    [JsonIgnore] public double PlayerPercent => State == ServerState.Online && Max > 0 ? Math.Clamp(Online * 100.0 / Max, 0, 100) : 0;
    [JsonIgnore] public bool HasVersion => !string.IsNullOrWhiteSpace(Version);
    [JsonIgnore] public string VersionText => string.IsNullOrWhiteSpace(Version) ? "Версия не определена" : Version;
    [JsonIgnore] public bool HasFavicon => Favicon is not null;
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

    [JsonIgnore]
    public IBrush StateSoftBrush => State switch
    {
        ServerState.Online => new SolidColorBrush(Color.Parse("#1F4BE3B0")),
        ServerState.Pinging => new SolidColorBrush(Color.Parse("#1FD99B26")),
        ServerState.Offline => new SolidColorBrush(Color.Parse("#1FE05A5A")),
        _ => new SolidColorBrush(Color.Parse("#148B93A1"))
    };

    [JsonIgnore]
    public IBrush StateBorderBrush => State switch
    {
        ServerState.Online => new SolidColorBrush(Color.Parse("#554BE3B0")),
        ServerState.Pinging => new SolidColorBrush(Color.Parse("#55D99B26")),
        ServerState.Offline => new SolidColorBrush(Color.Parse("#55E05A5A")),
        _ => new SolidColorBrush(Color.Parse("#338B93A1"))
    };

    [JsonIgnore]
    public IBrush LatencyBrush => LatencyLevel switch
    {
        3 => new SolidColorBrush(Color.Parse("#4BE3B0")),
        2 => new SolidColorBrush(Color.Parse("#D99B26")),
        1 => new SolidColorBrush(Color.Parse("#E05A5A")),
        _ => new SolidColorBrush(Color.Parse("#8B93A1"))
    };

    [JsonIgnore]
    public IBrush LatencySoftBrush => LatencyLevel switch
    {
        3 => new SolidColorBrush(Color.Parse("#1F4BE3B0")),
        2 => new SolidColorBrush(Color.Parse("#1FD99B26")),
        1 => new SolidColorBrush(Color.Parse("#1FE05A5A")),
        _ => new SolidColorBrush(Color.Parse("#148B93A1"))
    };

    [JsonIgnore]
    public IBrush LatencyBorderBrush => LatencyLevel switch
    {
        3 => new SolidColorBrush(Color.Parse("#554BE3B0")),
        2 => new SolidColorBrush(Color.Parse("#55D99B26")),
        1 => new SolidColorBrush(Color.Parse("#55E05A5A")),
        _ => new SolidColorBrush(Color.Parse("#338B93A1"))
    };

    public void RaiseStateBrush()
    {
        OnPropertyChanged(nameof(StateBrush));
        OnPropertyChanged(nameof(StateSoftBrush));
        OnPropertyChanged(nameof(StateBorderBrush));
    }
}
