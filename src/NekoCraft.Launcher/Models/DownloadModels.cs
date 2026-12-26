using System.Text.Json.Serialization;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Models;

public enum DownloadState
{
    Queued,
    Running,
    Completed,
    Failed,
    Cancelled
}

public enum DownloadIcon
{
    Download,
    Rocket,
    Mod,
    Pack,
    Server,
    Java
}

public sealed class DownloadJob : ObservableObject
{
    private string _title = string.Empty;
    private string _subtitle = string.Empty;
    private string _phase = string.Empty;
    private DownloadState _state = DownloadState.Queued;
    private DownloadIcon _icon = DownloadIcon.Download;
    private long _downloadedBytes;
    private long _totalBytes;
    private long _speed;
    private bool _isIndeterminate;
    private string? _error;
    private DateTime _startedUtc = DateTime.UtcNow;

    public string Title
    {
        get => _title;
        set => Set(ref _title, value);
    }

    public string Subtitle
    {
        get => _subtitle;
        set => Set(ref _subtitle, value);
    }

    public string Phase
    {
        get => _phase;
        set { if (Set(ref _phase, value)) OnPropertyChanged(nameof(DetailText)); }
    }

    public DownloadState State
    {
        get => _state;
        set
        {
            if (Set(ref _state, value))
                Raise(nameof(IsRunning), nameof(IsCompleted), nameof(IsFailed), nameof(StatusText), nameof(CanCancel), nameof(DetailText));
        }
    }

    public DownloadIcon Icon
    {
        get => _icon;
        set => Set(ref _icon, value);
    }

    public long DownloadedBytes
    {
        get => _downloadedBytes;
        set
        {
            if (Set(ref _downloadedBytes, value))
                Raise(nameof(ProgressValue), nameof(SizeText), nameof(PercentText), nameof(DetailText));
        }
    }

    public long TotalBytes
    {
        get => _totalBytes;
        set
        {
            if (Set(ref _totalBytes, value))
                Raise(nameof(ProgressValue), nameof(SizeText), nameof(PercentText), nameof(HasTotal), nameof(DetailText));
        }
    }

    public long Speed
    {
        get => _speed;
        set { if (Set(ref _speed, value)) Raise(nameof(SpeedText), nameof(DetailText)); }
    }

    public bool IsIndeterminate
    {
        get => _isIndeterminate;
        set => Set(ref _isIndeterminate, value);
    }

    public string? Error
    {
        get => _error;
        set { if (Set(ref _error, value)) Raise(nameof(DetailText)); }
    }

    public DateTime StartedUtc
    {
        get => _startedUtc;
        set => Set(ref _startedUtc, value);
    }

    [JsonIgnore] public bool IsRunning => State == DownloadState.Running;
    [JsonIgnore] public bool IsCompleted => State == DownloadState.Completed;
    [JsonIgnore] public bool IsFailed => State == DownloadState.Failed || State == DownloadState.Cancelled;
    [JsonIgnore] public bool CanCancel => State is DownloadState.Running or DownloadState.Queued;
    [JsonIgnore] public bool HasTotal => TotalBytes > 0;
    [JsonIgnore] public double ProgressValue => TotalBytes <= 0 ? 0 : Math.Clamp(DownloadedBytes / (double)TotalBytes * 100d, 0, 100);
    [JsonIgnore] public string SizeText => TotalBytes > 0 ? $"{Fmt.Bytes(DownloadedBytes)} / {Fmt.Bytes(TotalBytes)}" : Fmt.Bytes(DownloadedBytes);
    [JsonIgnore] public string PercentText => TotalBytes > 0 ? $"{ProgressValue:0}%" : string.Empty;
    [JsonIgnore] public string SpeedText => Speed > 0 ? Fmt.Speed(Speed) : string.Empty;

    [JsonIgnore]
    public string StatusText => State switch
    {
        DownloadState.Queued => "В очереди",
        DownloadState.Running => string.IsNullOrEmpty(Phase) ? "Загрузка" : Phase,
        DownloadState.Completed => "Готово",
        DownloadState.Failed => "Ошибка",
        _ => "Отменено"
    };

    [JsonIgnore]
    public string DetailText => State switch
    {
        DownloadState.Completed => string.IsNullOrWhiteSpace(Subtitle) ? "Всё скачано" : Subtitle,
        DownloadState.Failed => Error ?? "Не удалось завершить загрузку",
        DownloadState.Cancelled => "Загрузка отменена",
        _ when IsIndeterminate => string.IsNullOrWhiteSpace(Phase) ? "Подождите немного…" : Phase,
        _ => string.Join(" · ", new[] { SizeText, SpeedText }.Where(s => !string.IsNullOrWhiteSpace(s)))
    };
}

public enum LauncherTaskResult
{
    Completed,
    Cancelled
}
