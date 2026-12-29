using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

public sealed class CurseForgeException : Exception
{
    public CurseForgeException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>Поиск, файлы и зависимости модов CurseForge через официальный API (нужен API-ключ из настроек).</summary>
public sealed class CurseForgeService
{
    private const string Api = "https://api.curseforge.com/v1";
    private const int MinecraftGameId = 432;
    private const int LoaderForge = 1, LoaderFabric = 2, LoaderQuilt = 3, LoaderNeoForge = 4;

    private readonly SettingsService _settings;
    private readonly Dictionary<int, (string? Name, string? Icon)> _modInfo = new();
    private readonly Dictionary<CatalogKind, List<CategoryInfo>> _categories = new();

    public CurseForgeService(SettingsService settings) => _settings = settings;

    public string ApiKey
    {
        get
        {
            var fromEnv = Environment.GetEnvironmentVariable("NEKOCRAFT_CURSEFORGE_API_KEY");
            return string.IsNullOrWhiteSpace(fromEnv)
                ? _settings.Current.CurseForgeApiKey.Trim()
                : fromEnv.Trim();
        }
    }

    public static int ClassId(CatalogKind kind) => kind switch
    {
        CatalogKind.Mod => 6,
        CatalogKind.ResourcePack => 12,
        CatalogKind.Modpack => 4471,
        CatalogKind.Shader => 6552,
        _ => 6
    };

    public static int? LoaderType(LoaderKind loader) => loader switch
    {
        LoaderKind.Forge => LoaderForge,
        LoaderKind.Fabric => LoaderFabric,
        LoaderKind.Quilt => LoaderQuilt,
        LoaderKind.NeoForge => LoaderNeoForge,
        _ => null
    };

    public async Task<ModrinthSearchResult> SearchAsync(ModrinthSearchQuery query, CancellationToken ct = default)
    {
        var classId = ClassId(query.Kind);
        var parts = new List<string>
        {
            "gameId=" + MinecraftGameId,
            "classId=" + classId,
            "index=" + Math.Max(0, query.Offset),
            "pageSize=" + Math.Clamp(query.Limit, 1, 50),
            "sortOrder=desc"
        };
        var sortField = query.Sort switch
        {
            "downloads" => 6,
            "updated" => 3,
            "newest" => 11,
            _ => 2
        };
        parts.Add("sortField=" + sortField);
        if (!string.IsNullOrWhiteSpace(query.Query)) parts.Add("searchFilter=" + Uri.EscapeDataString(query.Query.Trim()));
        if (!string.IsNullOrWhiteSpace(query.GameVersion)) parts.Add("gameVersion=" + Uri.EscapeDataString(query.GameVersion.Trim()));
        if (query.Kind == CatalogKind.Mod && query.Loader is { } loader && LoaderType(loader) is { } loaderType)
            parts.Add("modLoaderType=" + loaderType);
        if (!string.IsNullOrWhiteSpace(query.Category) && query.Category != "all")
        {
            var categoryId = await ResolveCategoryIdAsync(query.Kind, query.Category, ct);
            if (categoryId is not null) parts.Add("categoryId=" + categoryId);
        }

        var root = await GetJsonAsync("mods/search?" + string.Join("&", parts), ct);
        var data = root["data"] as JsonArray ?? new JsonArray();
        var hits = new List<ModrinthProject>();
        foreach (var node in data)
        {
            if (node is JsonObject mod) hits.Add(ParseMod(mod, query.Kind));
        }

        var total = (int)GetLong(root["pagination"] as JsonObject, "totalCount");
        return new ModrinthSearchResult
        {
            Hits = hits,
            TotalHits = total > 0 ? total : hits.Count,
            Offset = query.Offset,
            Limit = query.Limit
        };
    }

    /// <summary>Подбирает лучший файл мода под версию и загрузчик сборки и возвращает ссылку на скачивание.</summary>
    public async Task<ModrinthVersionFile> GetBestFileAsync(int modId, GameInstance instance, CatalogKind kind, CancellationToken ct = default)
    {
        var parts = new List<string> { "index=0", "pageSize=50" };
        if (!string.IsNullOrWhiteSpace(instance.MinecraftVersion))
            parts.Add("gameVersion=" + Uri.EscapeDataString(instance.MinecraftVersion));
        if (kind == CatalogKind.Mod && LoaderType(instance.Loader) is { } loaderType)
            parts.Add("modLoaderType=" + loaderType);

        JsonNode root;
        try
        {
            root = await GetJsonAsync($"mods/{modId}/files?" + string.Join("&", parts), ct);
        }
        catch (CurseForgeException)
        {
            root = await GetJsonAsync($"mods/{modId}/files?index=0&pageSize=50", ct);
        }

        var files = (root["data"] as JsonArray ?? new JsonArray()).OfType<JsonObject>().ToList();
        var candidates = files.Where(f => FileMatches(f, instance, kind)).ToList();
        if (candidates.Count == 0)
        {
            var mc = string.IsNullOrWhiteSpace(instance.MinecraftVersion) ? "любую версию игры" : $"Minecraft {instance.MinecraftVersion}";
            throw new NoCompatibleVersionException(kind == CatalogKind.Mod
                ? $"Для {mc} · {instance.LoaderText} подходящего файла на CurseForge не нашлось."
                : $"Для {mc} подходящего файла на CurseForge не нашлось.");
        }

        var best = candidates
            .OrderBy(f => GetInt(f, "releaseType") is 1 ? 0 : GetInt(f, "releaseType") is 2 ? 1 : 2)
            .ThenByDescending(f => GetString(f, "fileDate") ?? string.Empty, StringComparer.Ordinal)
            .First();

        var fileId = GetLong(best, "id");
        var fileName = GetString(best, "fileName") ?? $"mod-{modId}-{fileId}.jar";
        var url = GetString(best, "downloadUrl");
        if (string.IsNullOrWhiteSpace(url))
        {
            var resolved = await GetJsonAsync($"mods/{modId}/files/{fileId}/download-url", ct);
            url = resolved["data"] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
        }
        if (string.IsNullOrWhiteSpace(url))
            throw new CurseForgeException("Автор запретил стороннее скачивание этого файла. Откройте страницу мода на CurseForge и скачайте вручную.");

        string? sha1 = null;
        if (best["hashes"] is JsonArray hashes)
        {
            foreach (var hash in hashes.OfType<JsonObject>())
            {
                if (GetInt(hash, "algo") == 1)
                {
                    sha1 = GetString(hash, "value");
                    break;
                }
            }
        }

        var dependencies = new List<ModrinthDependency>();
        if (best["dependencies"] is JsonArray deps)
        {
            foreach (var dep in deps.OfType<JsonObject>())
            {
                var depModId = GetLong(dep, "modId");
                if (depModId <= 0) continue;
                var relation = GetInt(dep, "relationType");
                var type = relation switch
                {
                    3 => "required",
                    2 => "optional",
                    5 => "incompatible",
                    _ => "embedded"
                };
                if (relation == 3)
                    dependencies.Add(new ModrinthDependency(depModId.ToString(), null, type));
            }
        }

        var releaseType = GetInt(best, "releaseType");
        var gameVersions = (best["gameVersions"] as JsonArray ?? new JsonArray())
            .Select(v => v is JsonValue jv && jv.TryGetValue<string>(out var s) ? s : null)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!)
            .ToList();
        var mcVersions = gameVersions.Where(v => char.IsDigit(v[0])).ToList();
        var loaders = gameVersions.Where(v => !char.IsDigit(v[0])).ToList();

        return new ModrinthVersionFile
        {
            VersionId = fileId.ToString(),
            ProjectId = modId.ToString(),
            VersionNumber = GetString(best, "displayName") ?? fileName,
            FileName = fileName,
            Url = url,
            Size = GetLong(best, "fileLength"),
            Sha1 = sha1,
            VersionType = releaseType switch { 2 => "beta", 3 => "alpha", _ => "release" },
            GameVersions = mcVersions,
            Loaders = loaders,
            Dependencies = dependencies
        };
    }

    /// <summary>Разрешает обязательные зависимости (relationType=3) рекурсивно, как в Modrinth.</summary>
    public async Task<List<ResolvedDependency>> ResolveDependenciesAsync(ModrinthVersionFile rootFile, GameInstance instance, CancellationToken ct = default)
    {
        var result = new List<ResolvedDependency>();
        var seenProjects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<ModrinthVersionFile>();
        queue.Enqueue(rootFile);
        var iterations = 0;

        while (queue.Count > 0 && result.Count < 24 && iterations++ < 60)
        {
            ct.ThrowIfCancellationRequested();
            var current = queue.Dequeue();
            foreach (var dep in current.Dependencies.Where(d => d.DependencyType == "required"))
            {
                if (!int.TryParse(dep.ProjectId, out var depModId) || depModId <= 0) continue;
                if (!seenProjects.Add(depModId.ToString())) continue;

                if (!_modInfo.TryGetValue(depModId, out var info))
                {
                    info = await GetModInfoAsync(depModId, ct);
                    _modInfo[depModId] = info;
                }

                var resolved = new ResolvedDependency
                {
                    ProjectId = depModId.ToString(),
                    Title = info.Name ?? $"Мод #{depModId}",
                    IconUrl = info.Icon
                };
                try
                {
                    var file = await GetBestFileAsync(depModId, instance, CatalogKind.Mod, ct);
                    resolved.File = file;
                    resolved.AlreadyInstalled = ModrinthService.FindExistingCopy(instance, CatalogKind.Mod, file.FileName) is not null;
                    queue.Enqueue(file);
                }
                catch (NoCompatibleVersionException ex)
                {
                    resolved.Problem = ex.Message;
                }
                catch (CurseForgeException ex)
                {
                    resolved.Problem = ex.Message;
                }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    resolved.Problem = "Не удалось получить файл зависимости.";
                }
                result.Add(resolved);
            }
        }

        return result;
    }

    private async Task<(string? Name, string? Icon)> GetModInfoAsync(int modId, CancellationToken ct)
    {
        try
        {
            var root = await GetJsonAsync($"mods/{modId}", ct);
            var mod = root["data"] as JsonObject;
            if (mod is null) return (null, null);
            var icon = (mod["logo"] as JsonObject) is { } logo ? GetString(logo, "thumbnailUrl") : null;
            return (GetString(mod, "name"), icon);
        }
        catch
        {
            return (null, null);
        }
    }

    private static bool FileMatches(JsonObject file, GameInstance instance, CatalogKind kind)
    {
        if (GetInt(file, "fileStatus") is 3 or 4) return false; // удалён или недоступен
        var gameVersions = (file["gameVersions"] as JsonArray ?? new JsonArray())
            .Select(v => v is JsonValue jv && jv.TryGetValue<string>(out var s) ? s : null)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Select(s => s!)
            .ToList();

        if (!string.IsNullOrWhiteSpace(instance.MinecraftVersion) &&
            !gameVersions.Any(v => string.Equals(v, instance.MinecraftVersion, StringComparison.OrdinalIgnoreCase)))
            return false;

        if (kind == CatalogKind.Mod)
        {
            var loaderName = instance.Loader switch
            {
                LoaderKind.Forge => "Forge",
                LoaderKind.NeoForge => "NeoForge",
                LoaderKind.Fabric => "Fabric",
                LoaderKind.Quilt => "Quilt",
                LoaderKind.LiteLoader => "LiteLoader",
                _ => null
            };
            if (loaderName is not null && gameVersions.Count > 0 &&
                !gameVersions.Any(v => string.Equals(v, loaderName, StringComparison.OrdinalIgnoreCase)))
                return false;
        }
        return true;
    }

    private async Task<int?> ResolveCategoryIdAsync(CatalogKind kind, string slug, CancellationToken ct)
    {
        if (!_categories.TryGetValue(kind, out var list))
        {
            list = new List<CategoryInfo>();
            try
            {
                var root = await GetJsonAsync($"categories?gameId={MinecraftGameId}&classId={ClassId(kind)}", ct);
                if (root["data"] is JsonArray arr)
                {
                    foreach (var node in arr.OfType<JsonObject>())
                    {
                        var name = GetString(node, "name") ?? string.Empty;
                        var catSlug = GetString(node, "slug") ?? name.ToLowerInvariant().Replace(' ', '-');
                        var id = GetInt(node, "id");
                        if (id > 0) list.Add(new CategoryInfo(id, catSlug, name));
                    }
                }
            }
            catch
            {
                /* если категории не загрузились — просто не фильтруем */
            }
            _categories[kind] = list;
        }

        var wanted = slug.Trim().ToLowerInvariant();
        return list.FirstOrDefault(c => string.Equals(c.Slug, wanted, StringComparison.OrdinalIgnoreCase)
                                        || string.Equals(c.Name, wanted, StringComparison.OrdinalIgnoreCase)
                                        || c.Slug.Contains(wanted) || c.Name.ToLowerInvariant().Contains(wanted))?.Id;
    }

    private static ModrinthProject ParseMod(JsonObject mod, CatalogKind kind)
    {
        var id = (int)GetLong(mod, "id");
        var slug = GetString(mod, "slug") ?? id.ToString();
        var name = GetString(mod, "name") ?? "Без названия";
        var summary = GetString(mod, "summary") ?? string.Empty;
        if (summary.Length > 220) summary = summary[..217].TrimEnd() + "…";

        var links = mod["links"] as JsonObject;
        var pageUrl = links is not null ? GetString(links, "websiteUrl") : null;
        var logo = mod["logo"] as JsonObject;
        var icon = logo is not null ? GetString(logo, "thumbnailUrl") : null;

        var authors = new List<string>();
        if (mod["authors"] is JsonArray authorArr)
        {
            foreach (var author in authorArr.OfType<JsonObject>())
            {
                var authorName = GetString(author, "name");
                if (!string.IsNullOrWhiteSpace(authorName)) authors.Add(authorName);
            }
        }

        var categories = new List<string>();
        if (mod["categories"] is JsonArray catArr)
        {
            foreach (var cat in catArr.OfType<JsonObject>())
            {
                var catSlug = GetString(cat, "slug") ?? GetString(cat, "name");
                if (!string.IsNullOrWhiteSpace(catSlug) && !categories.Contains(catSlug)) categories.Add(catSlug);
            }
        }

        var versions = new List<string>();
        var loaderSlugs = new List<string>();
        if (mod["latestFilesIndexes"] is JsonArray idxArr)
        {
            foreach (var idx in idxArr.OfType<JsonObject>())
            {
                var gv = GetString(idx, "gameVersion");
                if (!string.IsNullOrWhiteSpace(gv) && !versions.Contains(gv)) versions.Add(gv);
                var loader = GetInt(idx, "modLoader");
                var loaderSlug = loader switch
                {
                    LoaderForge => "forge",
                    LoaderFabric => "fabric",
                    LoaderQuilt => "quilt",
                    LoaderNeoForge => "neoforge",
                    _ => null
                };
                if (loaderSlug is not null && !categories.Contains(loaderSlug) && !loaderSlugs.Contains(loaderSlug))
                    loaderSlugs.Add(loaderSlug);
            }
        }
        categories.AddRange(loaderSlugs);

        var kindSlug = kind switch
        {
            CatalogKind.ResourcePack => "texture-packs",
            CatalogKind.Shader => "shaders",
            CatalogKind.Modpack => "modpacks",
            _ => "mc-mods"
        };
        if (string.IsNullOrWhiteSpace(pageUrl))
            pageUrl = $"https://www.curseforge.com/minecraft/{kindSlug}/{slug}";

        return new ModrinthProject
        {
            ProjectId = id.ToString(),
            Slug = slug,
            Title = name,
            Description = summary,
            Author = authors.Count > 0 ? string.Join(", ", authors) : "CurseForge",
            IconUrl = icon,
            Categories = categories,
            Versions = versions,
            Downloads = GetLong(mod, "downloadCount"),
            Kind = kind,
            Source = CatalogSource.CurseForge,
            PageUrl = pageUrl
        };
    }

    private async Task<JsonNode> GetJsonAsync(string path, CancellationToken ct)
    {
        var key = ApiKey;
        if (string.IsNullOrWhiteSpace(key))
            throw new CurseForgeException("CurseForge API Key не указан. Добавьте ключ из console.curseforge.com в Настройках → «Аккаунты и скины».");

        using var request = new HttpRequestMessage(HttpMethod.Get, $"{Api}/{path}");
        request.Headers.TryAddWithoutValidation("x-api-key", key);
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.UserAgent.ParseAdd("NekoCraft-Launcher/1.0");

        HttpResponseMessage response;
        try
        {
            response = await Net.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new CurseForgeException("Не удалось связаться с CurseForge. Проверьте интернет и повторите попытку.", ex);
        }

        using (response)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            if (response.StatusCode == HttpStatusCode.Forbidden)
                throw new CurseForgeException("CurseForge отклонил API-ключ (403). Проверьте ключ из console.curseforge.com в настройках.");
            if (response.StatusCode == HttpStatusCode.NotFound)
                throw new CurseForgeException("CurseForge не нашёл запрошенный мод или файл.");
            if (response.StatusCode == (HttpStatusCode)429)
                throw new CurseForgeException("CurseForge временно ограничил число запросов. Попробуйте чуть позже.");
            if (!response.IsSuccessStatusCode)
                throw new CurseForgeException($"CurseForge ответил ошибкой {(int)response.StatusCode}. Попробуйте позже.");

            try
            {
                return JsonNode.Parse(body) ?? throw new CurseForgeException("CurseForge вернул пустой ответ.");
            }
            catch (JsonException)
            {
                throw new CurseForgeException("CurseForge вернул неожиданный ответ.");
            }
        }
    }

    private static string? GetString(JsonObject? obj, string name)
        => obj?[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static long GetLong(JsonObject? obj, string name)
        => obj?[name] is JsonValue value && value.TryGetValue<long>(out var number) ? number : 0;

    private static int GetInt(JsonObject? obj, string name)
        => obj?[name] is JsonValue value && value.TryGetValue<int>(out var number) ? number
            : obj?[name] is JsonValue lv && lv.TryGetValue<long>(out var lnumber) ? (int)lnumber : 0;

    private sealed record CategoryInfo(int Id, string Slug, string Name);
}
