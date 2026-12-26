using System.Diagnostics;
using System.Security.Cryptography;
using System.Windows;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

public sealed record DownloadRequest(string Url, string Destination, long? ExpectedSize = null, string? Sha1 = null);

public sealed class DownloadManager : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly SemaphoreSlim _runGate = new(1, 1);
    private CancellationTokenSource? _currentCts;
    private DownloadJob? _activeJob;

    public DownloadJob? ActiveJob
    {
        get => _activeJob;
        private set
        {
            if (Set(ref _activeJob, value))
            {
                if (_activeJob is not null)
                    _activeJob.PropertyChanged += (_, _) => Updated?.Invoke(this, EventArgs.Empty);
                ActiveJobChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    public event EventHandler? ActiveJobChanged;
    public event EventHandler? Updated;

    public DownloadManager(SettingsService settings) => _settings = settings;

    public async Task<DownloadJob> RunAsync(DownloadJob job, Func<DownloadContext, Task> work)
    {
        await _runGate.WaitAsync();
        DownloadContext? context = null;
        try
        {
            _currentCts = new CancellationTokenSource();
            job.State = DownloadState.Running;
            job.StartedUtc = DateTime.UtcNow;
            job.IsIndeterminate = true;
            job.Speed = 0;
            ActiveJob = job;
            context = new DownloadContext(this, job, _currentCts.Token, Math.Clamp(_settings.Current.MaxParallelDownloads, 1, 16));

            await Task.Run(async () => await work(context), _currentCts.Token);

            context.FlushFinal();
            job.IsIndeterminate = false;
            job.Speed = 0;
            job.Phase = "Готово";
            if (job.TotalBytes <= 0) job.IsIndeterminate = false;
            job.State = DownloadState.Completed;
            return job;
        }
        catch (OperationCanceledException)
        {
            context?.FlushFinal();
            job.IsIndeterminate = false;
            job.Speed = 0;
            job.State = DownloadState.Cancelled;
            job.Phase = "Отменено";
            throw;
        }
        catch (Exception ex)
        {
            context?.FlushFinal();
            job.IsIndeterminate = false;
            job.Speed = 0;
            job.State = DownloadState.Failed;
            job.Error = Simplify(ex.Message);
            throw;
        }
        finally
        {
            _currentCts?.Dispose();
            _currentCts = null;
            _runGate.Release();
            Updated?.Invoke(this, EventArgs.Empty);
        }
    }

    public void CancelActive()
    {
        try { _currentCts?.Cancel(); } catch { /* ignored */ }
    }

    internal void Post(Action action)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) action();
        else dispatcher.BeginInvoke(action);
    }

    private static string Simplify(string message)
    {
        if (message.Contains("No such host", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("Name or service not known", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("имена", StringComparison.OrdinalIgnoreCase))
            return "Нет соединения с интернетом или сервер недоступен.";
        if (message.Contains("timed out", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("тайм-аут", StringComparison.OrdinalIgnoreCase) ||
            message.Contains("заданное время", StringComparison.OrdinalIgnoreCase))
            return "Сервер не ответил вовремя. Проверьте интернет и попробуйте снова.";
        return message;
    }
}

public sealed class DownloadContext
{
    private readonly DownloadManager _manager;
    private readonly DownloadJob _job;
    private readonly CancellationToken _token;
    private readonly int _maxParallel;
    private long _downloaded;
    private long _total;
    private volatile bool _indeterminate = true;
    private DateTime _lastFlush = DateTime.MinValue;
    private readonly Stopwatch _speedClock = Stopwatch.StartNew();
    private long _speedWindowBytes;
    private long _speed;

    internal DownloadContext(DownloadManager manager, DownloadJob job, CancellationToken token, int maxParallel)
    {
        _manager = manager;
        _job = job;
        _token = token;
        _maxParallel = Math.Max(1, maxParallel);
    }

    public CancellationToken Token => _token;
    public string? CurrentFile { get; private set; }

    public void SetPhase(string phase)
    {
        _manager.Post(() =>
        {
            _job.Phase = phase;
            _job.IsIndeterminate = _indeterminate;
        });
    }

    public void SetIndeterminate(bool value, string? phase = null)
    {
        _indeterminate = value;
        _manager.Post(() =>
        {
            _job.IsIndeterminate = value;
            if (phase is not null) _job.Phase = phase;
        });
    }

    public void SetTotal(long total)
    {
        Interlocked.Exchange(ref _total, Math.Max(0, total));
        _indeterminate = total <= 0;
        Flush(true);
    }

    public void AddTotal(long bytes)
    {
        if (bytes <= 0) return;
        var total = Interlocked.Add(ref _total, bytes);
        if (total > 0) _indeterminate = false;
        Flush();
    }

    public void ReportDownloaded(long bytes)
    {
        if (bytes <= 0) return;
        Interlocked.Add(ref _downloaded, bytes);
        Interlocked.Add(ref _speedWindowBytes, bytes);
        Flush();
    }

    private void Flush(bool force = false)
    {
        var now = DateTime.UtcNow;
        if (!force && (now - _lastFlush).TotalMilliseconds < 120) return;
        _lastFlush = now;

        if (_speedClock.Elapsed.TotalSeconds >= 0.7)
        {
            var window = Interlocked.Exchange(ref _speedWindowBytes, 0);
            _speed = (long)(window / _speedClock.Elapsed.TotalSeconds);
            _speedClock.Restart();
        }

        var downloaded = Interlocked.Read(ref _downloaded);
        var total = Interlocked.Read(ref _total);
        var speed = _speed;
        var indeterminate = _indeterminate && total <= 0;
        var fileName = CurrentFile;
        _manager.Post(() =>
        {
            _job.DownloadedBytes = downloaded;
            _job.TotalBytes = total;
            _job.Speed = speed;
            _job.IsIndeterminate = indeterminate;
            if (!string.IsNullOrEmpty(fileName) && _job.State == DownloadState.Running)
            {
                // Не затираем осмысленную фазу именем каждого файла.
            }
        });
    }

    internal void FlushFinal()
    {
        var downloaded = Interlocked.Read(ref _downloaded);
        var total = Interlocked.Read(ref _total);
        _manager.Post(() =>
        {
            _job.DownloadedBytes = downloaded;
            _job.TotalBytes = total;
            _job.Speed = 0;
            _job.IsIndeterminate = false;
        });
    }

    public async Task DownloadFileAsync(string url, string destination, long? expectedSize = null, string? sha1 = null)
    {
        await DownloadFileInternalAsync(new DownloadRequest(url, destination, expectedSize, sha1), _token);
    }

    public async Task DownloadManyAsync(IEnumerable<DownloadRequest> requests)
    {
        var list = requests.ToList();
        if (list.Count == 0) return;
        await Parallel.ForEachAsync(list, new ParallelOptions
        {
            MaxDegreeOfParallelism = _maxParallel,
            CancellationToken = _token
        }, async (request, ct) => await DownloadFileInternalAsync(request, ct));
    }

    private async Task DownloadFileInternalAsync(DownloadRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var destination = request.Destination;
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);

        if (File.Exists(destination))
        {
            var length = new FileInfo(destination).Length;
            if (request.ExpectedSize is null || request.ExpectedSize == length) return;
            try { File.Delete(destination); } catch { /* перезапишем */ }
        }

        CurrentFile = Path.GetFileName(destination);
        var temp = destination + ".part";
        using var response = await Net.Client.GetAsync(request.Url, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        var totalLength = response.Content.Headers.ContentLength;
        if (expectedSizeFromResponseNeeded(request, totalLength))
        {
            AddTotal(totalLength ?? 0);
        }

        await using (var input = await response.Content.ReadAsStreamAsync(ct))
        await using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
        {
            var buffer = new byte[81920];
            int read;
            while ((read = await input.ReadAsync(buffer, ct)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, read), ct);
                ReportDownloaded(read);
            }
        }

        if (!string.IsNullOrWhiteSpace(request.Sha1))
        {
            await using var verify = File.OpenRead(temp);
            var hash = await SHA1.HashDataAsync(verify, ct);
            if (!Convert.ToHexString(hash).Equals(request.Sha1, StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(temp); } catch { /* ignored */ }
                throw new IOException($"Файл повреждён при скачивании: {Path.GetFileName(destination)}. Попробуйте ещё раз.");
            }
        }

        File.Move(temp, destination, true);
    }

    private bool expectedSizeFromResponseNeeded(DownloadRequest request, long? totalLength)
    {
        // Если размер файла не был заявлен заранее, аккуратно увеличиваем общий счётчик.
        return request.ExpectedSize is null && totalLength is > 0 && Interlocked.Read(ref _total) == 0;
    }

    public async Task<string> GetStringAsync(string url, TimeSpan? timeout = null)
        => await Net.GetStringAsync(url, timeout ?? TimeSpan.FromSeconds(45), _token);

    public async Task<byte[]> GetBytesAsync(string url, TimeSpan? timeout = null)
        => await Net.GetBytesAsync(url, timeout ?? TimeSpan.FromSeconds(45), _token);
}
