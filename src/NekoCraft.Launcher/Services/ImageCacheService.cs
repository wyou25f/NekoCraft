using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NekoCraft.Launcher.Services;

public sealed class ImageCacheService
{
    private readonly AppPaths _paths;
    private readonly ConcurrentDictionary<string, Task<BitmapImage?>> _cache = new(StringComparer.OrdinalIgnoreCase);

    public ImageCacheService(AppPaths paths) => _paths = paths;

    public Task<BitmapImage?> GetAsync(string? url, int decodeWidth = 1000)
    {
        if (string.IsNullOrWhiteSpace(url)) return Task.FromResult<BitmapImage?>(null);
        var key = decodeWidth + "|" + url;
        return _cache.GetOrAdd(key, _ => LoadAsync(url, decodeWidth));
    }

    private async Task<BitmapImage?> LoadAsync(string url, int decodeWidth)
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

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bitmap.DecodePixelWidth = Math.Max(64, decodeWidth);
            bitmap.UriSource = new Uri(file, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch
        {
            return null;
        }
    }

    public static ImageSource? DecodeBase64Png(string? data)
    {
        if (string.IsNullOrWhiteSpace(data)) return null;
        try
        {
            var comma = data.IndexOf(',');
            var raw = comma >= 0 ? data[(comma + 1)..] : data;
            var bytes = Convert.FromBase64String(raw);
            if (bytes.Length == 0 || bytes.Length > 2_000_000) return null;
            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.DecodePixelWidth = 128;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }
}
