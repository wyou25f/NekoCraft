using System.Net.Http;
using System.Text.Json;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

/// <summary>Каталог скинов/плащей: SkinNeko (GitHub, ветки online/offline) или свой статический каталог.</summary>
public sealed class SkinCatalogService
{
    private static readonly TimeSpan HttpTimeout = TimeSpan.FromSeconds(25);
    private readonly AppPaths _paths;
    private readonly ProfileService _profile;
    private readonly SettingsService _settings;
    private readonly GitHubService _gitHub;
    private readonly AccountService _accounts;

    public SkinCatalogService(AppPaths paths, ProfileService profile, SettingsService settings, GitHubService gitHub, AccountService accounts)
    {
        _paths = paths;
        _profile = profile;
        _settings = settings;
        _gitHub = gitHub;
        _accounts = accounts;
    }

    public GitHubService GitHub => _gitHub;
    public SkinCatalog? Current { get; private set; }
    public bool LoadedFromCache { get; private set; }
    public bool IsConfigured => true;

    private string ConfiguredRoot
    {
        get
        {
            var root = (_settings.Current.SkinNekoRoot ?? string.Empty).Trim().TrimEnd('/');
            return string.IsNullOrWhiteSpace(root) ? SkinNekoDefaults.Root : root;
        }
    }

    /// <summary>SkinNeko-режим: свой URL не задан или он указывает на репозиторий SkinNeko.</summary>
    public bool IsSkinNeko
    {
        get
        {
            var raw = (_settings.Current.SkinSourceUrl ?? string.Empty).Trim().TrimEnd('/');
            return raw.Length == 0
                || raw.StartsWith(ConfiguredRoot, StringComparison.OrdinalIgnoreCase)
                || raw.Contains("SkinNeko", StringComparison.OrdinalIgnoreCase)
                || raw.Contains("{branch}", StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Ветка SkinNeko: online — только аккаунты Microsoft, offline — остальные (офлайн/legacy).</summary>
    public string Branch => _accounts.Active?.IsMicrosoft == true ? "online" : "offline";

    public string BranchLabel => Branch == "online"
        ? "online · аккаунт Microsoft"
        : "offline · офлайн-аккаунт";

    private (string Owner, string Repo)? RootRepo
    {
        get
        {
            if (!Uri.TryCreate(ConfiguredRoot, UriKind.Absolute, out var uri)) return null;
            if (!uri.Host.Equals("raw.githubusercontent.com", StringComparison.OrdinalIgnoreCase)) return null;
            var parts = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 2 ? (parts[0], parts[1]) : null;
        }
    }

    public string SkinNekoRepo => RootRepo is { } r ? $"{r.Owner}/{r.Repo}" : SkinNekoDefaults.Repo;

    public string SiteUrl
    {
        get
        {
            if (!IsSkinNeko) return BaseUrl;
            return RootRepo is { } r
                ? $"https://{r.Owner}.github.io/{r.Repo}/"
                : "https://github.com/wyou25f/SkinNeko";
        }
    }

    public string BaseUrl
    {
        get
        {
            var raw = (_settings.Current.SkinSourceUrl ?? string.Empty).Trim().TrimEnd('/');
            var root = ConfiguredRoot;
            if (raw.Length == 0) return $"{root}/{Branch}";
            if (raw.Contains("{branch}", StringComparison.OrdinalIgnoreCase))
                return raw.Replace("{branch}", Branch, StringComparison.OrdinalIgnoreCase);
            if (raw.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            {
                if (raw.EndsWith("/online", StringComparison.OrdinalIgnoreCase) ||
                    raw.EndsWith("/offline", StringComparison.OrdinalIgnoreCase))
                    return raw;
                return $"{raw}/{Branch}";
            }
            return raw;
        }
    }

    private string CacheFile
    {
        get
        {
            if (!IsSkinNeko) return _paths.CatalogCacheFile;
            var dir = Path.GetDirectoryName(_paths.CatalogCacheFile)!;
            return Path.Combine(dir, $"skins-catalog-{Branch}.json");
        }
    }

    public async Task<SkinCatalog> LoadAsync(CancellationToken ct = default)
    {
        var baseUrl = BaseUrl;
        var cacheFile = CacheFile;
        var catalogUrl = $"{baseUrl}/catalog.json?t={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}";
        string? json = null;
        string? networkError = null;
        LoadedFromCache = false;

        try
        {
            using var timeout = Net.Timeout(HttpTimeout, ct);
            using var response = await Net.Client.GetAsync(catalogUrl, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"HTTP {(int)response.StatusCode}");
            json = await response.Content.ReadAsStringAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            networkError = ex.Message;
            if (File.Exists(cacheFile))
            {
                try
                {
                    json = await File.ReadAllTextAsync(cacheFile, ct);
                    LoadedFromCache = true;
                }
                catch { json = null; }
            }
            if (json is null)
                throw new SkinException("Не удалось загрузить каталог скинов: " + Fmt.WithoutCodes(networkError));
        }

        SkinCatalog? catalog;
        try
        {
            catalog = JsonSerializer.Deserialize<SkinCatalog>(json, JsonFile.Options);
        }
        catch (JsonException ex)
        {
            throw new SkinException("Каталог скинов повреждён: catalog.json не является корректным JSON.", ex);
        }
        if (catalog is null) throw new SkinException("Каталог скинов пуст.");

        catalog.Skins ??= new List<SkinCatalogSkin>();
        catalog.Capes ??= new List<SkinCatalogCape>();
        catalog.Skins.RemoveAll(s => string.IsNullOrWhiteSpace(s.Id) || string.IsNullOrWhiteSpace(s.File));
        catalog.Capes.RemoveAll(c => string.IsNullOrWhiteSpace(c.Id) || string.IsNullOrWhiteSpace(c.File));
        foreach (var skin in catalog.Skins)
        {
            skin.Url = ResolveUrl(baseUrl, skin.File);
            skin.Tags ??= new List<string>();
            if (string.IsNullOrWhiteSpace(skin.Name)) skin.Name = skin.Id;
            if (string.IsNullOrWhiteSpace(skin.Model)) skin.Model = "classic";
        }
        foreach (var cape in catalog.Capes)
        {
            cape.Url = ResolveUrl(baseUrl, cape.File);
            cape.Tags ??= new List<string>();
            if (string.IsNullOrWhiteSpace(cape.Name)) cape.Name = cape.Id;
        }

        Current = catalog;
        if (!LoadedFromCache)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(cacheFile)!);
                await File.WriteAllTextAsync(cacheFile, json, ct);
            }
            catch { /* кэш не критичен */ }
        }
        return catalog;
    }

    public static string ResolveUrl(string baseUrl, string file)
    {
        var clean = file.Trim().Replace('\\', '/').TrimStart('/');
        if (clean.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            clean.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return clean;
        var segments = clean.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.EscapeDataString);
        return baseUrl.TrimEnd('/') + "/" + string.Join('/', segments);
    }

    public async Task FillPreviewsAsync(SkinCatalog catalog, CancellationToken ct = default)
    {
        using var gate = new SemaphoreSlim(4, 4);
        var tasks = new List<Task>();
        foreach (var skin in catalog.Skins)
        {
            if (skin.HasPreview || string.IsNullOrWhiteSpace(skin.Url)) continue;
            tasks.Add(LoadPreviewAsync(skin.Url, skin, isCape: false, gate, ct));
        }
        foreach (var cape in catalog.Capes)
        {
            if (cape.HasPreview || string.IsNullOrWhiteSpace(cape.Url)) continue;
            tasks.Add(LoadPreviewAsync(cape.Url, cape, isCape: true, gate, ct));
        }
        await Task.WhenAll(tasks);
    }

    private static async Task LoadPreviewAsync(string url, object target, bool isCape, SemaphoreSlim gate, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            var bytes = await Net.GetBytesAsync(url, TimeSpan.FromSeconds(20), ct);
            var texture = ProfileService.LoadBitmap(bytes);
            if (texture is null) return;
            var bitmap = isCape ? ProfileService.MakeCapePreview(texture) : texture;
            if (bitmap is null) return;
            if (target is SkinCatalogSkin skin) skin.Preview = bitmap;
            else if (target is SkinCatalogCape cape) cape.Preview = bitmap;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { /* превью не критично */ }
        finally
        {
            gate.Release();
        }
    }

    public async Task ApplySkinAsync(SkinCatalogSkin entry, int slotIndex, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(entry.Url)) throw new SkinException("У записи каталога нет ссылки на файл.");
        byte[] bytes;
        try
        {
            bytes = await Net.GetBytesAsync(entry.Url, HttpTimeout, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new SkinException("Не удалось скачать скин из каталога: " + Fmt.WithoutCodes(ex.Message), ex);
        }
        var source = string.IsNullOrWhiteSpace(entry.Author) ? "Каталог NekoCraft" : $"Каталог · {entry.Author}";
        await _profile.ImportSkinBytesAsync(bytes, entry.Name, slotIndex, source, entry.Model);
    }

    public async Task ApplyCapeAsync(SkinCatalogCape entry, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(entry.Url)) throw new SkinException("У записи каталога нет ссылки на файл.");
        byte[] bytes;
        try
        {
            bytes = await Net.GetBytesAsync(entry.Url, HttpTimeout, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new SkinException("Не удалось скачать плащ из каталога: " + Fmt.WithoutCodes(ex.Message), ex);
        }
        var source = string.IsNullOrWhiteSpace(entry.Author) ? "Каталог NekoCraft" : $"Каталог · {entry.Author}";
        await _profile.ImportCapeBytesAsync(bytes, entry.Name, source);
    }

    public Task<string> PublishSkinAsync(
        byte[] png, string name, string model, IReadOnlyList<string> tags, Action<string>? status = null,
        CancellationToken ct = default)
        => _gitHub.PublishAsync(false, png, name, model, tags, status,
            targetBranch: IsSkinNeko ? Branch : null,
            repoOverride: IsSkinNeko ? SkinNekoRepo : null,
            playerName: _accounts.Active?.Name,
            ct: ct);

    public Task<string> PublishCapeAsync(
        byte[] png, string name, IReadOnlyList<string> tags, Action<string>? status = null,
        CancellationToken ct = default)
        => _gitHub.PublishAsync(true, png, name, "classic", tags, status,
            targetBranch: IsSkinNeko ? Branch : null,
            repoOverride: IsSkinNeko ? SkinNekoRepo : null,
            playerName: _accounts.Active?.Name,
            ct: ct);
}
