using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

public sealed record GameVersionInfo(string Id, string Type, string Url, DateTime ReleaseTime);
public sealed record VersionManifest(LatestVersionInfo Latest, List<GameVersionInfo> Versions);
public sealed record LatestVersionInfo(string Release, string Snapshot);
public sealed record InstalledProfile(string Id, string JsonPath, string GameRoot);
public sealed record ForgePromotions(string? Recommended, string? Latest);

public sealed record ForgeSupport(string? Version, string? Recommended, string? Latest)
{
    public bool IsSupported => !string.IsNullOrWhiteSpace(Version);
}

public sealed record FabricSupport(string? LoaderVersion)
{
    public bool IsSupported => !string.IsNullOrWhiteSpace(LoaderVersion);
}

public sealed record NeoForgeSupport(string? Version, bool IsLegacy)
{
    public bool IsSupported => !string.IsNullOrWhiteSpace(Version);
}

public sealed record OptiFineVersion(string Type, string Patch, string FileName, string Forge)
{
    public string Spec => $"{Type}/{Patch}";
    public bool IsPreview => Patch.StartsWith("pre", StringComparison.OrdinalIgnoreCase)
                             || FileName.StartsWith("preview_", StringComparison.OrdinalIgnoreCase);
    public string DisplayName => $"OptiFine {Type.Replace('_', ' ')} {Patch}";
    public string DownloadUrl => $"https://bmclapi2.bangbang93.com/optifine/{MinecraftVersion}/{Type}/{Patch}";
    public string MinecraftVersion { get; init; } = string.Empty;
}

public sealed record OptiFineSupport(OptiFineVersion? Stable, OptiFineVersion? Preview)
{
    public OptiFineVersion? Best => Stable ?? Preview;
    public bool IsSupported => Best is not null;
}

public sealed record LoaderOption(
    LoaderKind Kind,
    string Name,
    bool IsAvailable,
    string? Version,
    string VersionLabel,
    string? Reason,
    bool IsPreview = false)
{
    public string StatusText => IsAvailable
        ? VersionLabel
        : Reason ?? "Недоступно";
}

public sealed record LoaderAvailability(string MinecraftVersion, IReadOnlyList<LoaderOption> Options)
{
    public LoaderOption Get(LoaderKind kind)
        => Options.FirstOrDefault(o => o.Kind == kind)
           ?? new LoaderOption(kind, kind.Display(), false, null, kind.Display(), "Не удалось проверить загрузчик");
}

public sealed class MinecraftMetaService
{
    private const string ManifestUrl = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
    private const string ForgePromotionsUrl = "https://files.minecraftforge.net/net/minecraftforge/forge/promotions_slim.json";
    private const string ForgeMavenMetadataUrl = "https://maven.minecraftforge.net/net/minecraftforge/forge/maven-metadata.xml";
    private const string NeoForgeMavenMetadataUrl = "https://maven.neoforged.net/releases/net/neoforged/neoforge/maven-metadata.xml";
    private const string NeoForgeLegacyMavenMetadataUrl = "https://maven.neoforged.net/releases/net/neoforged/forge/maven-metadata.xml";
    private const string FabricApi = "https://meta.fabricmc.net/v2";
    private const string OptiFineApi = "https://bmclapi2.bangbang93.com/optifine";

    private readonly AppPaths _paths;
    private VersionManifest? _manifest;
    private readonly Dictionary<string, JsonObject> _versionCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (DateTime Fetched, Dictionary<string, ForgePromotions> Promos)> _forgeCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (DateTime Fetched, FabricSupport Support)> _fabricCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (DateTime Fetched, OptiFineSupport Support)> _optifineCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (DateTime Fetched, IReadOnlyList<OptiFineVersion> Versions)> _optifineVersionsCache = new(StringComparer.OrdinalIgnoreCase);
    private (DateTime Fetched, List<string> Versions)? _forgeMaven;
    private (DateTime Fetched, List<string> Versions)? _neoForgeMaven;
    private (DateTime Fetched, List<string> Versions)? _neoForgeLegacyMaven;

    public MinecraftMetaService(AppPaths paths) => _paths = paths;

    public async Task<VersionManifest> GetManifestAsync(bool force = false, CancellationToken ct = default)
    {
        if (!force && _manifest is not null) return _manifest;
        var cacheFile = Path.Combine(_paths.MetaRoot, "version_manifest_v2.json");
        var info = new FileInfo(cacheFile);
        string? json = null;
        if (!force && info.Exists && DateTime.UtcNow - info.LastWriteTimeUtc < TimeSpan.FromHours(3))
            json = await File.ReadAllTextAsync(cacheFile, ct);

        if (json is null)
        {
            try
            {
                json = await Net.GetStringAsync(ManifestUrl, TimeSpan.FromSeconds(25), ct);
                await File.WriteAllTextAsync(cacheFile, json, ct);
            }
            catch when (info.Exists)
            {
                json = await File.ReadAllTextAsync(cacheFile, ct);
            }
        }

        _manifest = ParseManifest(json!);
        return _manifest;
    }

    private static VersionManifest ParseManifest(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var latest = root.GetProperty("latest");
        var versions = new List<GameVersionInfo>();
        if (root.TryGetProperty("versions", out var versionsEl))
        {
            foreach (var v in versionsEl.EnumerateArray())
            {
                var id = v.GetProperty("id").GetString() ?? string.Empty;
                var type = v.GetProperty("type").GetString() ?? "release";
                var url = v.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
                var releaseTime = DateTime.MinValue;
                if (v.TryGetProperty("releaseTime", out var rt))
                    DateTime.TryParse(rt.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out releaseTime);
                if (id.Length > 0 && url.Length > 0) versions.Add(new GameVersionInfo(id, type, url, releaseTime));
            }
        }
        return new VersionManifest(
            new LatestVersionInfo(latest.GetProperty("release").GetString() ?? "", latest.GetProperty("snapshot").GetString() ?? ""),
            versions);
    }

    public async Task<IReadOnlyList<GameVersionInfo>> GetReleasesAsync(CancellationToken ct = default)
    {
        var manifest = await GetManifestAsync(ct: ct);
        return manifest.Versions.Where(v => v.Type == "release").ToList();
    }

    public async Task<JsonObject> GetVersionJsonAsync(string versionId, CancellationToken ct = default)
    {
        if (_versionCache.TryGetValue(versionId, out var cached)) return cached;
        var dir = Path.Combine(_paths.VersionsRoot, versionId);
        var file = Path.Combine(dir, versionId + ".json");
        if (File.Exists(file))
        {
            try
            {
                var node = JsonNode.Parse(await File.ReadAllTextAsync(file, ct)) as JsonObject
                           ?? throw new InvalidDataException("Пустой JSON версии.");
                _versionCache[versionId] = node;
                return node;
            }
            catch { /* скачаем заново */ }
        }

        var manifest = await GetManifestAsync(ct: ct);
        var entry = manifest.Versions.FirstOrDefault(v => v.Id.Equals(versionId, StringComparison.OrdinalIgnoreCase))
                    ?? throw new InvalidOperationException($"Версия Minecraft {versionId} не найдена.");
        var json = await Net.GetStringAsync(entry.Url, TimeSpan.FromSeconds(30), ct);
        Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(file, json, ct);
        var parsed = JsonNode.Parse(json) as JsonObject
                     ?? throw new InvalidDataException("Не удалось разобрать JSON версии.");
        _versionCache[versionId] = parsed;
        return parsed;
    }

    public async Task<Dictionary<string, ForgePromotions>> GetForgePromotionsAsync(bool force = false, CancellationToken ct = default)
    {
        if (_forgeCache.TryGetValue("all", out var cache) && !force && DateTime.UtcNow - cache.Fetched < TimeSpan.FromHours(3))
            return cache.Promos;

        var file = Path.Combine(_paths.MetaRoot, "forge-promotions.json");
        string? json = null;
        var info = new FileInfo(file);
        if (!force && info.Exists && DateTime.UtcNow - info.LastWriteTimeUtc < TimeSpan.FromHours(6))
            json = await File.ReadAllTextAsync(file, ct);

        if (json is null)
        {
            try
            {
                json = await Net.GetStringAsync(ForgePromotionsUrl, TimeSpan.FromSeconds(25), ct);
                await File.WriteAllTextAsync(file, json, ct);
            }
            catch when (info.Exists)
            {
                json = await File.ReadAllTextAsync(file, ct);
            }
        }

        var promos = new Dictionary<string, ForgePromotions>(StringComparer.OrdinalIgnoreCase);
        var latestByVersion = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var recommendedByVersion = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using (var doc = JsonDocument.Parse(json ?? "{}"))
        {
            if (doc.RootElement.TryGetProperty("promos", out var promosEl))
            {
                foreach (var prop in promosEl.EnumerateObject())
                {
                    var key = prop.Name;
                    var value = prop.Value.GetString() ?? "";
                    if (key.EndsWith("-latest", StringComparison.OrdinalIgnoreCase))
                        latestByVersion[key[..^7]] = value;
                    else if (key.EndsWith("-recommended", StringComparison.OrdinalIgnoreCase))
                        recommendedByVersion[key[..^12]] = value;
                }
            }
        }

        foreach (var version in latestByVersion.Keys.Union(recommendedByVersion.Keys))
        {
            promos[version] = new ForgePromotions(
                recommendedByVersion.GetValueOrDefault(version),
                latestByVersion.GetValueOrDefault(version));
        }

        _forgeCache["all"] = (DateTime.UtcNow, promos);
        return promos;
    }

    public async Task<ForgePromotions?> GetForgePromotionsForAsync(string minecraftVersion, CancellationToken ct = default)
    {
        var promos = await GetForgePromotionsAsync(ct: ct);
        return promos.GetValueOrDefault(minecraftVersion);
    }

    public string ForgeInstallerUrl(string minecraftVersion, string forgeVersion)
    {
        var v = forgeVersion.StartsWith(minecraftVersion + "-", StringComparison.OrdinalIgnoreCase)
            ? forgeVersion
            : $"{minecraftVersion}-{forgeVersion}";
        return $"https://maven.minecraftforge.net/net/minecraftforge/forge/{v}/forge-{v}-installer.jar";
    }

    public async Task<FabricSupport> GetFabricSupportAsync(string minecraftVersion, CancellationToken ct = default)
    {
        if (_fabricCache.TryGetValue(minecraftVersion, out var cached) &&
            DateTime.UtcNow - cached.Fetched < TimeSpan.FromHours(3))
            return cached.Support;

        var url = $"{FabricApi}/versions/loader/{Uri.EscapeDataString(minecraftVersion)}";
        using var response = await Net.Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound)
        {
            var none = new FabricSupport(null);
            _fabricCache[minecraftVersion] = (DateTime.UtcNow, none);
            return none;
        }

        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            var none = new FabricSupport(null);
            _fabricCache[minecraftVersion] = (DateTime.UtcNow, none);
            return none;
        }

        string? stable = null;
        string? fallback = null;
        foreach (var entry in doc.RootElement.EnumerateArray())
        {
            if (!entry.TryGetProperty("loader", out var loader)) continue;
            var version = loader.TryGetProperty("version", out var v) ? v.GetString() : null;
            if (string.IsNullOrWhiteSpace(version)) continue;
            fallback ??= version;
            if (loader.TryGetProperty("stable", out var stableFlag) && stableFlag.ValueKind == JsonValueKind.True)
            {
                stable = version;
                break;
            }
        }

        var support = new FabricSupport(stable ?? fallback);
        _fabricCache[minecraftVersion] = (DateTime.UtcNow, support);
        return support;
    }

    public async Task<string> GetFabricLoaderVersionAsync(string minecraftVersion, CancellationToken ct = default)
    {
        var support = await GetFabricSupportAsync(minecraftVersion, ct);
        return support.LoaderVersion
               ?? throw new InvalidOperationException($"Fabric не поддерживает Minecraft {minecraftVersion}.");
    }

    public async Task<ForgeSupport> GetForgeSupportAsync(string minecraftVersion, CancellationToken ct = default)
    {
        var promos = await GetForgePromotionsAsync(ct: ct);
        var promo = promos.GetValueOrDefault(minecraftVersion);
        if (promo is not null)
        {
            var version = promo.Recommended ?? promo.Latest;
            if (!string.IsNullOrWhiteSpace(version))
                return new ForgeSupport(version, promo.Recommended, promo.Latest);
        }

        // Промо-файл не знает о версии — проверяем полный список артефактов Forge.
        var all = await GetForgeMavenVersionsAsync(ct);
        var prefix = minecraftVersion + "-";
        var matches = all
            .Where(v => v.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(v => v[prefix.Length..])
            .Where(v => v.Length > 0)
            .ToList();
        if (matches.Count == 0) return new ForgeSupport(null, null, null);

        string? best = null;
        foreach (var candidate in matches)
            if (best is null || CompareDottedVersions(candidate, best) > 0) best = candidate;
        return new ForgeSupport(best, null, best);
    }

    private async Task<List<string>> GetForgeMavenVersionsAsync(CancellationToken ct)
    {
        if (_forgeMaven is { } cached && DateTime.UtcNow - cached.Fetched < TimeSpan.FromHours(6))
            return cached.Versions;

        var file = Path.Combine(_paths.MetaRoot, "forge-maven-metadata.xml");
        string? xml = null;
        var info = new FileInfo(file);
        if (info.Exists && DateTime.UtcNow - info.LastWriteTimeUtc < TimeSpan.FromHours(12))
            xml = await File.ReadAllTextAsync(file, ct);
        if (xml is null)
        {
            xml = await Net.GetStringAsync(ForgeMavenMetadataUrl, TimeSpan.FromSeconds(30), ct);
            await File.WriteAllTextAsync(file, xml, ct);
        }

        var versions = new List<string>();
        try
        {
            var doc = XDocument.Parse(xml);
            foreach (var element in doc.Descendants("version"))
            {
                var value = element.Value.Trim();
                if (value.Length > 0) versions.Add(value);
            }
        }
        catch { /* повреждённый кэш — проверим позже */ }

        _forgeMaven = (DateTime.UtcNow, versions);
        return versions;
    }

    private static int CompareDottedVersions(string left, string right)
    {
        static int[] Parts(string value)
        {
            var dash = value.IndexOf('-');
            if (dash >= 0) value = value[..dash];
            return value.Split('.').Select(part => int.TryParse(part, out var n) ? n : 0).ToArray();
        }

        var a = Parts(left);
        var b = Parts(right);
        var length = Math.Max(a.Length, b.Length);
        for (var i = 0; i < length; i++)
        {
            var av = i < a.Length ? a[i] : 0;
            var bv = i < b.Length ? b[i] : 0;
            if (av != bv) return av.CompareTo(bv);
        }
        return 0;
    }

    /// <summary>NeoForged публикует свои сборки на отдельном maven, без промо-файла Forge.</summary>
    public async Task<NeoForgeSupport> GetNeoForgeSupportAsync(string minecraftVersion, CancellationToken ct = default)
    {
        // NeoForge для 1.20.1 — форк Forge с артефактом net.neoforged:forge и префиксом версии.
        if (string.Equals(minecraftVersion, "1.20.1", StringComparison.OrdinalIgnoreCase))
        {
            var legacy = await GetNeoForgeMavenVersionsAsync(legacy: true, ct);
            var matches = legacy
                .Where(v => v.StartsWith("1.20.1-", StringComparison.OrdinalIgnoreCase))
                .Select(v => v["1.20.1-".Length..])
                .Where(v => v.Length > 0 && !IsUnstable(v))
                .ToList();
            if (matches.Count == 0) return new NeoForgeSupport(null, true);

            string? bestLegacy = null;
            foreach (var candidate in matches)
                if (bestLegacy is null || CompareDottedVersions(candidate, bestLegacy) > 0) bestLegacy = candidate;
            return new NeoForgeSupport(bestLegacy, true);
        }

        var series = NeoForgeSeries(minecraftVersion);
        if (series is null) return new NeoForgeSupport(null, false);

        var versions = await GetNeoForgeMavenVersionsAsync(legacy: false, ct);
        var prefix = series + ".";
        var stable = versions
            .Where(v => v.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && !IsUnstable(v))
            .ToList();
        if (stable.Count == 0) return new NeoForgeSupport(null, false);

        string? best = null;
        foreach (var candidate in stable)
            if (best is null || CompareDottedVersions(candidate, best) > 0) best = candidate;
        return new NeoForgeSupport(best, false);
    }

    private static bool IsUnstable(string version)
        => version.Contains("beta", StringComparison.OrdinalIgnoreCase)
           || version.Contains("alpha", StringComparison.OrdinalIgnoreCase);

    /// <summary>Сопоставление версии Minecraft с серией NeoForge. Только проверенные пары.</summary>
    private static string? NeoForgeSeries(string minecraftVersion)
    {
        if (minecraftVersion.StartsWith("26.", StringComparison.OrdinalIgnoreCase))
        {
            var parts = minecraftVersion.Split('.');
            return parts.Length >= 3
                ? string.Join('.', parts)
                : minecraftVersion + ".0";
        }

        return minecraftVersion switch
        {
            "1.20.2" => "20.2",
            "1.20.4" => "20.4",
            "1.20.6" => "20.6",
            "1.21" => "21.0",
            "1.21.1" => "21.1",
            "1.21.3" => "21.3",
            "1.21.4" => "21.4",
            "1.21.5" => "21.5",
            "1.21.8" => "21.8",
            "1.21.10" => "21.10",
            "1.21.11" => "21.11",
            _ => null
        };
    }

    private async Task<List<string>> GetNeoForgeMavenVersionsAsync(bool legacy, CancellationToken ct)
    {
        var cached = legacy ? _neoForgeLegacyMaven : _neoForgeMaven;
        if (cached is { } current && DateTime.UtcNow - current.Fetched < TimeSpan.FromHours(6))
            return current.Versions;

        var url = legacy ? NeoForgeLegacyMavenMetadataUrl : NeoForgeMavenMetadataUrl;
        var file = Path.Combine(_paths.MetaRoot, legacy ? "neoforge-legacy-maven.xml" : "neoforge-maven.xml");
        var info = new FileInfo(file);
        string? xml = null;
        if (info.Exists && DateTime.UtcNow - info.LastWriteTimeUtc < TimeSpan.FromHours(12))
            xml = await File.ReadAllTextAsync(file, ct);

        if (xml is null)
        {
            try
            {
                xml = await Net.GetStringAsync(url, TimeSpan.FromSeconds(30), ct);
                await File.WriteAllTextAsync(file, xml, ct);
            }
            catch when (info.Exists)
            {
                xml = await File.ReadAllTextAsync(file, ct);
            }
        }

        var versions = new List<string>();
        try
        {
            var doc = XDocument.Parse(xml ?? string.Empty);
            foreach (var element in doc.Descendants("version"))
            {
                var value = element.Value.Trim();
                if (value.Length > 0) versions.Add(value);
            }
        }
        catch { /* повреждённый кэш — проверим позже */ }

        var entry = (DateTime.UtcNow, versions);
        if (legacy) _neoForgeLegacyMaven = entry;
        else _neoForgeMaven = entry;
        return versions;
    }

    public string NeoForgeInstallerUrl(string minecraftVersion, string version)
    {
        if (string.Equals(minecraftVersion, "1.20.1", StringComparison.OrdinalIgnoreCase))
        {
            var full = version.StartsWith("1.20.1-", StringComparison.OrdinalIgnoreCase)
                ? version
                : $"1.20.1-{version}";
            return $"https://maven.neoforged.net/releases/net/neoforged/forge/{full}/forge-{full}-installer.jar";
        }

        return $"https://maven.neoforged.net/releases/net/neoforged/neoforge/{version}/neoforge-{version}-installer.jar";
    }

    public async Task<OptiFineSupport> GetOptiFineSupportAsync(string minecraftVersion, CancellationToken ct = default)
    {
        if (_optifineCache.TryGetValue(minecraftVersion, out var cached) &&
            DateTime.UtcNow - cached.Fetched < TimeSpan.FromHours(3))
            return cached.Support;

        var list = await GetOptiFineVersionsAsync(minecraftVersion, ct);
        OptiFineVersion? stable = null;
        OptiFineVersion? preview = null;
        foreach (var version in list)
        {
            if (version.IsPreview)
            {
                if (preview is null || CompareOptiFine(version, preview) > 0) preview = version;
            }
            else
            {
                if (stable is null || CompareOptiFine(version, stable) > 0) stable = version;
            }
        }

        var support = new OptiFineSupport(stable, preview);
        _optifineCache[minecraftVersion] = (DateTime.UtcNow, support);
        return support;
    }

    public async Task<IReadOnlyList<OptiFineVersion>> GetOptiFineVersionsAsync(string minecraftVersion, CancellationToken ct = default)
    {
        if (_optifineVersionsCache.TryGetValue(minecraftVersion, out var cached) &&
            DateTime.UtcNow - cached.Fetched < TimeSpan.FromHours(3))
            return cached.Versions;

        var url = $"{OptiFineApi}/{Uri.EscapeDataString(minecraftVersion)}";
        var cacheFile = Path.Combine(_paths.CacheRoot, "optifine",
            string.Concat(minecraftVersion.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)) + ".json");

        // Свежий диск-кэш позволяет открыть диалог создания без ожидания BMCLAPI.
        var cacheInfo = new FileInfo(cacheFile);
        if (cacheInfo.Exists && DateTime.UtcNow - cacheInfo.LastWriteTimeUtc < TimeSpan.FromHours(3))
        {
            try
            {
                var disk = ParseOptiFineVersions(await File.ReadAllTextAsync(cacheFile, ct), minecraftVersion);
                _optifineVersionsCache[minecraftVersion] = (DateTime.UtcNow, disk);
                return disk;
            }
            catch { /* повреждённый кэш — обновим из сети */ }
        }

        const int attempts = 2;
        string? json = null;
        Exception? failure = null;
        for (var attempt = 0; attempt < attempts; attempt++)
        {
            try
            {
                using var timeout = Net.Timeout(TimeSpan.FromSeconds(12), ct);
                using var response = await Net.Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound)
                {
                    var none = Array.Empty<OptiFineVersion>();
                    _optifineVersionsCache[minecraftVersion] = (DateTime.UtcNow, none);
                    return none;
                }

                if (IsTransient(response.StatusCode))
                {
                    failure = new HttpRequestException(
                        $"BMCLAPI временно недоступен ({(int)response.StatusCode}).");
                    if (attempt < attempts - 1)
                    {
                        await Task.Delay(500, ct);
                        continue;
                    }
                    break;
                }

                response.EnsureSuccessStatusCode();
                json = await response.Content.ReadAsStringAsync(timeout.Token);
                break;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
            {
                failure = ex;
                if (attempt < attempts - 1) await Task.Delay(500, ct);
            }
        }

        if (json is null)
        {
            // Если BMCLAPI временно лежит, честнее показать последний успешный список,
            // чем объявить OptiFine несуществующим для этой версии.
            if (File.Exists(cacheFile))
                json = await File.ReadAllTextAsync(cacheFile, ct);
            else
                throw new HttpRequestException(
                    "BMCLAPI не отвечает даже после повторов. " + Fmt.WithoutCodes(failure?.Message ?? ""), failure);
        }
        else
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(cacheFile)!);
                await File.WriteAllTextAsync(cacheFile, json, ct);
            }
            catch { /* кэш не критичен для работы */ }
        }

        var result = ParseOptiFineVersions(json, minecraftVersion);
        _optifineVersionsCache[minecraftVersion] = (DateTime.UtcNow, result);
        return result;
    }

    private static List<OptiFineVersion> ParseOptiFineVersions(string json, string minecraftVersion)
    {
        var result = new List<OptiFineVersion>();
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return result;
        foreach (var entry in doc.RootElement.EnumerateArray())
        {
            var type = entry.TryGetProperty("type", out var t) ? t.GetString() : null;
            var patch = entry.TryGetProperty("patch", out var p) ? p.GetString() : null;
            var filename = entry.TryGetProperty("filename", out var f) ? f.GetString() : null;
            var forge = entry.TryGetProperty("forge", out var fg) ? fg.GetString() : null;
            if (string.IsNullOrWhiteSpace(type) || string.IsNullOrWhiteSpace(patch)) continue;
            result.Add(new OptiFineVersion(type, patch, filename ?? string.Empty, forge ?? string.Empty)
            {
                MinecraftVersion = minecraftVersion
            });
        }
        return result;
    }

    private static bool IsTransient(HttpStatusCode status)
        => status is HttpStatusCode.RequestTimeout
            or HttpStatusCode.TooManyRequests
            or HttpStatusCode.InternalServerError
            or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable
            or HttpStatusCode.GatewayTimeout;

    private static int CompareOptiFine(OptiFineVersion a, OptiFineVersion b)
    {
        var byType = NaturalCompare(a.Type, b.Type);
        return byType != 0 ? byType : NaturalCompare(a.Patch, b.Patch);
    }

    private static int NaturalCompare(string left, string right)
    {
        var i = 0;
        var j = 0;
        while (i < left.Length && j < right.Length)
        {
            if (char.IsDigit(left[i]) && char.IsDigit(right[j]))
            {
                var startA = i;
                var startB = j;
                while (i < left.Length && char.IsDigit(left[i])) i++;
                while (j < right.Length && char.IsDigit(right[j])) j++;
                var na = int.Parse(left[startA..i], CultureInfo.InvariantCulture);
                var nb = int.Parse(right[startB..j], CultureInfo.InvariantCulture);
                if (na != nb) return na.CompareTo(nb);
            }
            else
            {
                var ca = char.ToUpperInvariant(left[i]);
                var cb = char.ToUpperInvariant(right[j]);
                if (ca != cb) return ca.CompareTo(cb);
                i++;
                j++;
            }
        }
        return (left.Length - i).CompareTo(right.Length - j);
    }

    public async Task<LoaderAvailability> GetLoaderAvailabilityAsync(string minecraftVersion, CancellationToken ct = default)
    {
        var vanilla = new LoaderOption(LoaderKind.Vanilla, "Vanilla", true, null, "Без загрузчика", null);
        var forgeTask = SafeOption(LoaderKind.Forge, async () =>
        {
            var support = await GetForgeSupportAsync(minecraftVersion, ct);
            if (!support.IsSupported)
                return new LoaderOption(LoaderKind.Forge, "Forge", false, null, "Forge",
                    $"Forge не выпускался для Minecraft {minecraftVersion}");
            var label = support.Recommended is not null
                ? $"Forge {support.Version} · рекомендованная"
                : $"Forge {support.Version}";
            return new LoaderOption(LoaderKind.Forge, "Forge", true, support.Version, label, null);
        }, ct);

        var fabricTask = SafeOption(LoaderKind.Fabric, async () =>
        {
            var support = await GetFabricSupportAsync(minecraftVersion, ct);
            if (!support.IsSupported)
                return new LoaderOption(LoaderKind.Fabric, "Fabric", false, null, "Fabric",
                    $"Fabric не поддерживает Minecraft {minecraftVersion}");
            return new LoaderOption(LoaderKind.Fabric, "Fabric", true, support.LoaderVersion,
                $"Fabric {support.LoaderVersion}", null);
        }, ct);

        var neoForgeTask = SafeOption(LoaderKind.NeoForge, async () =>
        {
            var support = await GetNeoForgeSupportAsync(minecraftVersion, ct);
            if (!support.IsSupported)
                return new LoaderOption(LoaderKind.NeoForge, "NeoForge", false, null, "NeoForge",
                    $"NeoForge не выпускал стабильную версию для Minecraft {minecraftVersion}");
            var label = support.IsLegacy
                ? $"NeoForge {support.Version} · для 1.20.1"
                : $"NeoForge {support.Version}";
            return new LoaderOption(LoaderKind.NeoForge, "NeoForge", true, support.Version, label, null);
        }, ct);

        var optifineTask = SafeOption(LoaderKind.OptiFine, async () =>
        {
            var support = await GetOptiFineSupportAsync(minecraftVersion, ct);
            if (support.Best is not { } best)
                return new LoaderOption(LoaderKind.OptiFine, "OptiFine", false, null, "OptiFine",
                    $"OptiFine не выпускался для Minecraft {minecraftVersion}");
            var label = best.IsPreview ? $"{best.DisplayName} · preview" : best.DisplayName;
            return new LoaderOption(LoaderKind.OptiFine, "OptiFine", true, best.Spec, label, null, best.IsPreview);
        }, ct);

        var resolved = await Task.WhenAll(forgeTask, neoForgeTask, fabricTask, optifineTask);
        var options = new List<LoaderOption> { vanilla };
        options.AddRange(resolved);

        // Комбинированный вариант имеет смысл только когда оба компонента реально доступны.
        var forgeOption = options.FirstOrDefault(o => o.Kind == LoaderKind.Forge);
        var optifineOption = options.FirstOrDefault(o => o.Kind == LoaderKind.OptiFine);
        if (forgeOption is { IsAvailable: true, Version: { Length: > 0 } forgeVersion }
            && optifineOption is { IsAvailable: true, VersionLabel: { Length: > 0 } optifineLabel })
        {
            options.Add(new LoaderOption(
                LoaderKind.ForgeOptiFine,
                "Forge + OptiFine",
                true,
                forgeVersion,
                $"{forgeOption.VersionLabel} + {optifineLabel}",
                null,
                optifineOption.IsPreview));
        }

        return new LoaderAvailability(minecraftVersion, options);
    }

    private static async Task<LoaderOption> SafeOption(LoaderKind kind, Func<Task<LoaderOption>> body, CancellationToken ct)
    {
        try
        {
            return await body();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new LoaderOption(kind, kind.Display(), false, null, kind.Display(),
                $"Не удалось проверить {kind.Display()}: {Fmt.WithoutCodes(ex.Message)}");
        }
    }

    public async Task<JsonObject> GetFabricProfileAsync(string minecraftVersion, string loaderVersion, CancellationToken ct = default)
    {
        var id = FabricProfileId(minecraftVersion, loaderVersion);
        var dir = Path.Combine(_paths.VersionsRoot, id);
        var file = Path.Combine(dir, id + ".json");
        if (_versionCache.TryGetValue(id, out var cached)) return cached;
        if (File.Exists(file))
        {
            try
            {
                var node = JsonNode.Parse(await File.ReadAllTextAsync(file, ct)) as JsonObject;
                if (node is not null)
                {
                    _versionCache[id] = node;
                    return node;
                }
            }
            catch { /* ignored */ }
        }

        var url = $"{FabricApi}/versions/loader/{Uri.EscapeDataString(minecraftVersion)}/{Uri.EscapeDataString(loaderVersion)}/profile/json";
        var json = await Net.GetStringAsync(url, TimeSpan.FromSeconds(25), ct);
        var profile = JsonNode.Parse(json) as JsonObject
                      ?? throw new InvalidDataException("Fabric вернул пустой профиль.");
        profile["id"] = id;
        Directory.CreateDirectory(dir);
        await File.WriteAllTextAsync(file, profile.ToJsonString(JsonFile.Options), ct);
        _versionCache[id] = profile;
        return profile;
    }

    public static string FabricProfileId(string mc, string loader) => $"fabric-loader-{loader}-{mc}";

    public async Task<InstalledProfile?> FindInstalledForgeAsync(GameInstance instance, CancellationToken ct = default)
    {
        if (!Directory.Exists(_paths.VersionsRoot)) return null;
        InstalledProfile? fallback = null;
        foreach (var dir in Directory.EnumerateDirectories(_paths.VersionsRoot))
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.json"))
            {
                try
                {
                    var node = JsonNode.Parse(await File.ReadAllTextAsync(file, ct)) as JsonObject;
                    if (node is null) continue;
                    var id = node["id"]?.GetValue<string>() ?? Path.GetFileNameWithoutExtension(file);
                    var inherits = node["inheritsFrom"]?.GetValue<string>() ?? "";
                    if (!string.Equals(inherits, instance.MinecraftVersion, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!id.Contains("forge", StringComparison.OrdinalIgnoreCase)) continue;
                    if (LooksLikeNeoForge(id, node)) continue;
                    var result = new InstalledProfile(id, file, _paths.MetaRoot);
                    if (instance.LoaderVersion is { Length: > 0 } required && id.Contains(required, StringComparison.OrdinalIgnoreCase))
                        return result;
                    fallback ??= result;
                }
                catch { /* не наш профиль */ }
            }
        }
        return fallback;
    }

    public async Task<InstalledProfile?> FindInstalledNeoForgeAsync(GameInstance instance, CancellationToken ct = default)
    {
        if (!Directory.Exists(_paths.VersionsRoot)) return null;
        InstalledProfile? fallback = null;
        foreach (var dir in Directory.EnumerateDirectories(_paths.VersionsRoot))
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.json"))
            {
                try
                {
                    var node = JsonNode.Parse(await File.ReadAllTextAsync(file, ct)) as JsonObject;
                    if (node is null) continue;
                    var id = node["id"]?.GetValue<string>() ?? Path.GetFileNameWithoutExtension(file);
                    var inherits = node["inheritsFrom"]?.GetValue<string>() ?? "";
                    if (!string.Equals(inherits, instance.MinecraftVersion, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!LooksLikeNeoForge(id, node)) continue;
                    var result = new InstalledProfile(id, file, _paths.MetaRoot);
                    if (instance.LoaderVersion is { Length: > 0 } required && id.Contains(required, StringComparison.OrdinalIgnoreCase))
                        return result;
                    fallback ??= result;
                }
                catch { /* не наш профиль */ }
            }
        }
        return fallback;
    }

    private static bool LooksLikeNeoForge(string id, JsonObject node)
    {
        if (id.Contains("neoforge", StringComparison.OrdinalIgnoreCase)) return true;
        if (node["libraries"] is not JsonArray libraries) return false;
        foreach (var library in libraries.OfType<JsonObject>())
        {
            var name = library["name"]?.GetValue<string>() ?? string.Empty;
            if (name.StartsWith("net.neoforged", StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    public async Task<JsonObject> ReadLocalProfileAsync(InstalledProfile profile, CancellationToken ct = default)
    {
        if (_versionCache.TryGetValue(profile.Id, out var cached)) return cached;
        var node = JsonNode.Parse(await File.ReadAllTextAsync(profile.JsonPath, ct)) as JsonObject
                   ?? throw new InvalidDataException("Не удалось прочитать профиль загрузчика.");
        _versionCache[profile.Id] = node;
        return node;
    }

    public async Task<InstalledProfile?> FindInstalledOptiFineAsync(GameInstance instance, CancellationToken ct = default)
    {
        if (!Directory.Exists(_paths.VersionsRoot)) return null;
        var expected = string.IsNullOrWhiteSpace(instance.LoaderVersion)
            ? null
            : instance.LoaderVersion.Replace('/', '_');

        InstalledProfile? fallback = null;
        foreach (var dir in Directory.EnumerateDirectories(_paths.VersionsRoot))
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.json"))
            {
                try
                {
                    var node = JsonNode.Parse(await File.ReadAllTextAsync(file, ct)) as JsonObject;
                    if (node is null) continue;
                    var id = node["id"]?.GetValue<string>() ?? Path.GetFileNameWithoutExtension(file);
                    var inherits = node["inheritsFrom"]?.GetValue<string>() ?? "";
                    if (!string.Equals(inherits, instance.MinecraftVersion, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!id.Contains("OptiFine", StringComparison.OrdinalIgnoreCase)) continue;
                    var result = new InstalledProfile(id, file, _paths.MetaRoot);
                    if (expected is not null && id.Contains(expected, StringComparison.OrdinalIgnoreCase))
                        return result;
                    if (!id.Contains("forge", StringComparison.OrdinalIgnoreCase)) fallback ??= result;
                }
                catch { /* не наш профиль */ }
            }
        }
        return fallback;
    }

    public static string OptiFineInstallerUrl(string minecraftVersion, string spec)
    {
        var parts = spec.Split('/', 2);
        var type = parts.Length == 2 ? parts[0] : "HD_U";
        var patch = parts.Length == 2 ? parts[1] : parts[0];
        return $"{OptiFineApi}/{Uri.EscapeDataString(minecraftVersion)}/{Uri.EscapeDataString(type)}/{Uri.EscapeDataString(patch)}";
    }

    public static string OptiFineProfileSuffix(string spec)
    {
        var parts = spec.Split('/', 2);
        return parts.Length == 2 ? $"{parts[0]}_{parts[1]}" : spec;
    }

    public bool IsBaseVersionDownloaded(string versionId)
        => File.Exists(Path.Combine(_paths.VersionsRoot, versionId, versionId + ".jar"));
}
