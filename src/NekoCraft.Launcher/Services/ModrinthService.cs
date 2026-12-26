using System.Globalization;
using System.Text.Json;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

public sealed class ModrinthService
{
    private const string Api = "https://api.modrinth.com/v2";

    public async Task<ModrinthSearchResult> SearchAsync(ModrinthSearchQuery query, CancellationToken ct = default)
    {
        var facets = new List<List<string>>
        {
            new() { $"project_type:{query.Kind.ProjectType()}" }
        };
        if (!string.IsNullOrWhiteSpace(query.GameVersion))
            facets.Add(new List<string> { $"versions:{query.GameVersion}" });
        if (query.Kind == CatalogKind.Mod && query.Loader is { } loader && loader != LoaderKind.Vanilla)
            facets.Add(new List<string> { $"categories:{loader.Slug()}" });
        if (!string.IsNullOrWhiteSpace(query.Category) && query.Category != "all")
            facets.Add(new List<string> { $"categories:{query.Category}" });

        var facetsJson = JsonSerializer.Serialize(facets);
        var index = query.Sort switch
        {
            "downloads" => "downloads",
            "follows" => "follows",
            "newest" => "newest",
            "updated" => "updated",
            _ => "relevance"
        };
        var url = $"{Api}/search?query={Uri.EscapeDataString(query.Query ?? string.Empty)}" +
                  $"&limit={Math.Clamp(query.Limit, 1, 50)}&offset={Math.Max(0, query.Offset)}&index={index}" +
                  $"&facets={Uri.EscapeDataString(facetsJson)}";

        var json = await Net.GetStringAsync(url, TimeSpan.FromSeconds(20), ct);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var result = new ModrinthSearchResult
        {
            TotalHits = GetLong(root, "total_hits"),
            Offset = GetInt(root, "offset"),
            Limit = GetInt(root, "limit")
        };

        if (!root.TryGetProperty("hits", out var hits)) return result;
        foreach (var hit in hits.EnumerateArray())
        {
            var projectId = GetString(hit, "project_id");
            var slug = GetString(hit, "slug");
            var title = GetString(hit, "title");
            if (string.IsNullOrWhiteSpace(projectId) || string.IsNullOrWhiteSpace(title)) continue;

            var categories = GetStringArray(hit, "categories");
            var versions = GetStringArray(hit, "versions");
            var icon = GetString(hit, "icon_url");
            result.Hits.Add(new ModrinthProject
            {
                ProjectId = projectId,
                Slug = slug,
                Title = title,
                Description = GetString(hit, "description"),
                Author = GetString(hit, "author"),
                IconUrl = string.IsNullOrWhiteSpace(icon) ? null : icon,
                Categories = categories,
                Versions = versions,
                Downloads = GetLong(hit, "downloads"),
                Follows = GetLong(hit, "follows"),
                Kind = query.Kind
            });
        }

        return result;
    }

    public async Task<ModrinthVersionFile> GetBestFileAsync(
        string projectId,
        GameInstance instance,
        CatalogKind kind,
        CancellationToken ct = default)
    {
        var query = new List<string>();
        if (!string.IsNullOrWhiteSpace(instance.MinecraftVersion))
            query.Add("game_versions=" + Uri.EscapeDataString(JsonSerializer.Serialize(new[] { instance.MinecraftVersion })));
        if (kind == CatalogKind.Mod)
            query.Add("loaders=" + Uri.EscapeDataString(JsonSerializer.Serialize(new[] { instance.Loader.Slug() })));

        var url = $"{Api}/project/{Uri.EscapeDataString(projectId)}/version";
        if (query.Count > 0) url += "?" + string.Join("&", query);

        var json = await Net.GetStringAsync(url, TimeSpan.FromSeconds(25), ct);
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("Modrinth вернул неожиданный ответ.");

        var candidates = new List<(DateTime Date, string Type, ModrinthVersionFile File)>();
        foreach (var version in doc.RootElement.EnumerateArray())
        {
            var file = ParseVersionFile(version);
            if (file is null) continue;
            var date = DateTime.TryParse(GetString(version, "date_published"), CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal, out var parsed) ? parsed : DateTime.MinValue;
            candidates.Add((date, file.VersionType, file));
        }

        if (candidates.Count == 0)
            throw new NoCompatibleVersionException(kind == CatalogKind.Mod
                ? $"Для Minecraft {instance.MinecraftVersion} · {instance.LoaderText} подходящей версии не нашлось."
                : $"Для Minecraft {instance.MinecraftVersion} подходящей версии не нашлось.");

        var ordered = candidates
            .OrderBy(c => c.Type == "release" ? 0 : c.Type == "beta" ? 1 : 2)
            .ThenByDescending(c => c.Date)
            .Select(c => c.File)
            .ToList();
        return ordered[0];
    }

    private static ModrinthVersionFile? ParseVersionFile(JsonElement version)
    {
        if (!version.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array) return null;
        JsonElement? chosen = null;
        foreach (var f in files.EnumerateArray())
        {
            if (chosen is null) chosen = f;
            if (f.TryGetProperty("primary", out var primary) && primary.ValueKind == JsonValueKind.True)
            {
                chosen = f;
                break;
            }
        }
        if (chosen is null) return null;
        var file = chosen.Value;
        var url = GetString(file, "url");
        var fileName = GetString(file, "filename");
        if (string.IsNullOrWhiteSpace(url) || string.IsNullOrWhiteSpace(fileName)) return null;

        var deps = new List<ModrinthDependency>();
        if (version.TryGetProperty("dependencies", out var dependencies) && dependencies.ValueKind == JsonValueKind.Array)
        {
            foreach (var d in dependencies.EnumerateArray())
            {
                if (d.ValueKind != JsonValueKind.Object) continue;
                var type = GetString(d, "dependency_type");
                if (string.IsNullOrWhiteSpace(type)) type = "required";
                if (type is not ("required" or "optional" or "incompatible" or "embedded")) type = "required";
                var projectId = GetString(d, "project_id");
                var versionId = GetString(d, "version_id");
                if (string.IsNullOrWhiteSpace(projectId) && string.IsNullOrWhiteSpace(versionId)) continue;
                deps.Add(new ModrinthDependency(
                    string.IsNullOrWhiteSpace(projectId) ? null : projectId,
                    string.IsNullOrWhiteSpace(versionId) ? null : versionId,
                    type));
            }
        }

        return new ModrinthVersionFile
        {
            VersionId = GetString(version, "id"),
            ProjectId = GetString(version, "project_id"),
            VersionNumber = GetString(version, "version_number"),
            FileName = Path.GetFileName(fileName),
            Url = url,
            Size = GetLong(file, "size"),
            Sha1 = file.TryGetProperty("hashes", out var hashes) ? GetString(hashes, "sha1") : null,
            VersionType = GetString(version, "version_type"),
            GameVersions = GetStringArray(version, "game_versions"),
            Loaders = GetStringArray(version, "loaders"),
            Dependencies = deps
        };
    }

    private readonly Dictionary<string, (string Title, string? IconUrl)> _projectInfoCache = new(StringComparer.OrdinalIgnoreCase);

    private async Task<(string Title, string? IconUrl)> GetProjectInfoAsync(string projectId, CancellationToken ct)
    {
        if (_projectInfoCache.TryGetValue(projectId, out var cached)) return cached;
        try
        {
            var json = await Net.GetStringAsync($"{Api}/project/{Uri.EscapeDataString(projectId)}", TimeSpan.FromSeconds(15), ct);
            using var doc = JsonDocument.Parse(json);
            var title = GetString(doc.RootElement, "title");
            var icon = GetString(doc.RootElement, "icon_url");
            var info = (string.IsNullOrWhiteSpace(title) ? projectId : title, string.IsNullOrWhiteSpace(icon) ? null : icon);
            _projectInfoCache[projectId] = info;
            return info;
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            return (projectId, null);
        }
    }

    private async Task<ModrinthVersionFile?> GetVersionFileByIdAsync(string versionId, CancellationToken ct)
    {
        try
        {
            var json = await Net.GetStringAsync($"{Api}/version/{Uri.EscapeDataString(versionId)}", TimeSpan.FromSeconds(15), ct);
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object ? ParseVersionFile(doc.RootElement) : null;
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Разрешает обязательные зависимости версии (включая транзитивные) под конкретную сборку.
    /// Уже установленные файлы помечаются, но не исключаются из списка.
    /// </summary>
    public async Task<List<ResolvedDependency>> ResolveDependenciesAsync(
        ModrinthVersionFile rootFile,
        GameInstance instance,
        CancellationToken ct = default)
    {
        var result = new List<ResolvedDependency>();
        var seenProjects = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<ModrinthVersionFile>();
        queue.Enqueue(rootFile);
        var guard = 0;

        while (queue.Count > 0 && result.Count < 24 && guard++ < 60)
        {
            var current = queue.Dequeue();
            foreach (var dep in current.Dependencies)
            {
                ct.ThrowIfCancellationRequested();
                if (dep.DependencyType != "required") continue;
                if (result.Count >= 24) break;

                ModrinthVersionFile? file = null;
                var projectId = dep.ProjectId ?? string.Empty;
                string? problem = null;
                try
                {
                    if (!string.IsNullOrWhiteSpace(dep.VersionId))
                    {
                        file = await GetVersionFileByIdAsync(dep.VersionId, ct);
                        if (string.IsNullOrWhiteSpace(projectId) && file is not null) projectId = file.ProjectId;
                    }
                    if (file is null && !string.IsNullOrWhiteSpace(projectId))
                        file = await GetBestFileAsync(projectId, instance, CatalogKind.Mod, ct);
                }
                catch (OperationCanceledException) { throw; }
                catch (NoCompatibleVersionException ex)
                {
                    problem = ex.Message;
                }
                catch (Exception ex)
                {
                    problem = Fmt.WithoutCodes(ex.Message);
                }

                var key = !string.IsNullOrWhiteSpace(projectId) ? projectId : file?.Url ?? dep.VersionId ?? string.Empty;
                if (string.IsNullOrEmpty(key) || !seenProjects.Add(key)) continue;

                var info = !string.IsNullOrWhiteSpace(projectId)
                    ? await GetProjectInfoAsync(projectId, ct)
                    : (Title: file?.FileName ?? "Зависимость", IconUrl: (string?)null);

                if (file is null && problem is null)
                    problem = "Не удалось найти обязательную зависимость.";

                var installed = file is not null && FindExistingCopy(instance, CatalogKind.Mod, file.FileName) is not null;
                result.Add(new ResolvedDependency
                {
                    ProjectId = projectId,
                    Title = info.Title,
                    IconUrl = info.IconUrl,
                    File = file,
                    AlreadyInstalled = installed,
                    Problem = file is null ? problem ?? "Файл не найден." : null
                });

                if (file is not null && file.Dependencies.Any(d => d.DependencyType == "required"))
                    queue.Enqueue(file);
            }
        }

        return result;
    }

    /// <summary>Популярные проекты того же типа, совместимые с версией игры (и загрузчиком для модов).</summary>
    public async Task<List<ModrinthProject>> GetCompatibleAsync(
        CatalogKind kind,
        GameInstance instance,
        string? excludeProjectId,
        int limit,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(instance.MinecraftVersion)) return new List<ModrinthProject>();
        if (kind == CatalogKind.Modpack) return new List<ModrinthProject>();
        var search = new ModrinthSearchQuery
        {
            Kind = kind,
            GameVersion = instance.MinecraftVersion,
            Loader = kind == CatalogKind.Mod ? instance.Loader : null,
            Sort = "downloads",
            Offset = 0,
            Limit = Math.Clamp(limit + 4, 4, 20)
        };
        var result = await SearchAsync(search, ct);
        return result.Hits
            .Where(h => !string.Equals(h.ProjectId, excludeProjectId, StringComparison.OrdinalIgnoreCase))
            .Take(limit)
            .ToList();
    }

    public static string InstallDirectory(GameInstance instance, CatalogKind kind) => kind switch
    {
        CatalogKind.Mod => instance.ModsDirectory,
        CatalogKind.ResourcePack => instance.ResourcePacksDirectory,
        CatalogKind.Shader => instance.ShaderPacksDirectory,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Для этого типа нет папки установки.")
    };

    public static string InstallPath(GameInstance instance, CatalogKind kind, string fileName)
        => Path.Combine(InstallDirectory(instance, kind), Path.GetFileName(fileName));

    /// <summary>Ищет файл с тем же именем в папке модов, ресурспаков или шейдеров сборки.</summary>
    public static string? FindExistingCopy(GameInstance instance, CatalogKind kind, string fileName)
    {
        if (kind is not (CatalogKind.Mod or CatalogKind.ResourcePack or CatalogKind.Shader)) return null;
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        var name = Path.GetFileName(fileName);
        if (string.IsNullOrWhiteSpace(name)) return null;
        try
        {
            var directory = InstallDirectory(instance, kind);
            if (!Directory.Exists(directory)) return null;
            var direct = Path.Combine(directory, name);
            if (File.Exists(direct)) return direct;
            return Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly)
                .FirstOrDefault(f => string.Equals(Path.GetFileName(f), name, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return null;
        }
    }

    private static string GetString(JsonElement element, string property)
        => element.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : string.Empty;

    private static long GetLong(JsonElement element, string property)
        => element.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;

    private static int GetInt(JsonElement element, string property)
        => element.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) ? n : 0;

    private static List<string> GetStringArray(JsonElement element, string property)
    {
        var list = new List<string>();
        if (element.TryGetProperty(property, out var v) && v.ValueKind == JsonValueKind.Array)
            list.AddRange(v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString() ?? ""));
        return list;
    }
}

public sealed class NoCompatibleVersionException : Exception
{
    public NoCompatibleVersionException(string message) : base(message) { }
}
