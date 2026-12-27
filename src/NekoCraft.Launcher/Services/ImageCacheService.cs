using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Media.Imaging;

namespace NekoCraft.Launcher.Services;

public sealed class ImageCacheService
{
    private readonly AppPaths _paths;
    private readonly ConcurrentDictionary<string, Task<Bitmap?>> _cache = new(StringComparer.OrdinalIgnoreCase);

    public ImageCacheService(AppPaths paths) => _paths = paths;

    public Task<Bitmap?> GetAsync(string? url, int decodeWidth = 1000)
    {
        if (string.IsNullOrWhiteSpace(url)) return Task.FromResult<Bitmap?>(null);
        var key = decodeWidth + "|" + url;
        return _cache.GetOrAdd(key, _ => LoadAsync(url, decodeWidth));
    }

    private async Task<Bitmap?> LoadAsync(string url, int decodeWidth)
    {
        try
        {
            var hash = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(url))).ToLowerInvariant();
            var file = Path.Combine(_paths.ImageCacheRoot, hash + ".img");
            if (!File.Exists(file) || new FileInfo(file).Length == 0)
            {
                var bytes = await Net.GetBytesAsync(url, TimeSpan.FromSeconds(25));
                if (bytes.Length == 0) return null;
                await File.WriteAllBytesAsync(file, bytes);
            }

            return DecodeFile(file, decodeWidth);
        }
        catch
        {
            return null;
        }
    }

    private static Bitmap? DecodeFile(string file, int decodeWidth)
    {
        try
        {
            using var fs = File.OpenRead(file);
            using var ms = new MemoryStream();
            fs.CopyTo(ms);
            ms.Position = 0;
            try
            {
                var width = Math.Max(64, decodeWidth);
                return Bitmap.DecodeToWidth(ms, width, BitmapInterpolationMode.MediumQuality);
            }
            catch
            {
                ms.Position = 0;
                return new Bitmap(ms);
            }
        }
        catch
        {
            return null;
        }
    }

    public static Avalonia.Media.IImage? DecodeBase64Png(string? data)
    {
        if (string.IsNullOrWhiteSpace(data)) return null;
        try
        {
            var comma = data.IndexOf(',');
            var raw = comma >= 0 ? data[(comma + 1)..] : data;
            var bytes = Convert.FromBase64String(raw);
            if (bytes.Length == 0 || bytes.Length > 2_000_000) return null;
            using var ms = new MemoryStream(bytes);
            return Bitmap.DecodeToWidth(ms, 128);
        }
        catch
        {
            return null;
        }
    }
}
