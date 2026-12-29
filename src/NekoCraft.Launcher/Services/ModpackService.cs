using System.IO.Compression;
using System.Text.Json;
using Avalonia.Threading;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

/// <summary>Устанавливает .mrpack с Modrinth в новую сборку: скачивает файлы и распаковывает overrides.</summary>
public sealed class ModpackService
{
    private readonly AppPaths _paths;
    private readonly InstanceService _instances;
    private readonly MinecraftMetaService _meta;

    public ModpackService(AppPaths paths, InstanceService instances, MinecraftMetaService meta)
    {
        _paths = paths;
        _instances = instances;
        _meta = meta;
    }

    public async Task<GameInstance> InstallAsync(
        ModrinthProject project,
        ModrinthVersionFile file,
        DownloadContext ctx)
    {
        var ct = ctx.Token;
        var cacheDir = Path.Combine(_paths.CacheRoot, "modpacks");
        Directory.CreateDirectory(cacheDir);
        var packPath = Path.Combine(cacheDir, Guid.NewGuid().ToString("N") + "-" + Path.GetFileName(file.FileName));
        GameInstance? instance = null;

        try
        {
            ctx.SetPhase("Скачиваем модпак…");
            ctx.SetTotal(file.Size);
            await ctx.DownloadFileAsync(file.Url, packPath, file.Size, file.Sha1);

            ctx.SetIndeterminate(true, "Читаем модпак…");
            MrpackIndex index;
            try
            {
                index = ReadIndex(packPath);
            }
            catch (InvalidDataException ex)
            {
                throw new InvalidOperationException("Файл не похож на модпак Modrinth (.mrpack): " + ex.Message);
            }

            var mcVersion = index.Dependencies.GetValueOrDefault("minecraft");
            if (string.IsNullOrWhiteSpace(mcVersion))
                throw new InvalidOperationException("В модпаке не указана версия Minecraft.");

            var (loader, loaderVersion) = await ResolveLoaderAsync(index.Dependencies, mcVersion, ct);
            var name = string.IsNullOrWhiteSpace(index.Name) ? project.Title : index.Name.Trim();
            if (name.Length > 60) name = name[..60].Trim();

            instance = new GameInstance
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = name,
                MinecraftVersion = mcVersion,
                Loader = loader,
                LoaderVersion = loaderVersion,
                IconStyle = Math.Abs(project.Title.Sum(c => (int)c)) % 5,
                Note = $"Модпак {project.Title}",
                CreatedUtc = DateTime.UtcNow
            };
            instance.DirectoryName = UniqueDirectoryName(name, instance.Id);
            _instances.EnsureFolders(instance);

            var requests = new List<DownloadRequest>();
            var totalExtra = 0L;
            foreach (var entry in index.Files)
            {
                if (string.Equals(entry.Client, "unsupported", StringComparison.OrdinalIgnoreCase)) continue;
                if (entry.Downloads.Count == 0) continue;
                var relative = NormalizeRelative(entry.Path);
                if (relative is null) continue;
                var destination = _paths.SafeJoin(instance.GameRoot, relative);
                requests.Add(new DownloadRequest(entry.Downloads[0], destination, entry.FileSize > 0 ? entry.FileSize : null, entry.Sha1));
                if (entry.FileSize > 0) totalExtra += entry.FileSize;
            }

            if (requests.Count > 0)
            {
                ctx.SetPhase($"Скачиваем файлы модпака ({requests.Count})…");
                ctx.AddTotal(totalExtra);
                await ctx.DownloadManyAsync(requests);
            }

            ct.ThrowIfCancellationRequested();
            ctx.SetIndeterminate(true, "Распаковываем overrides…");
            ExtractOverrides(packPath, instance.GameRoot);

            // Установка идёт в фоне (Task.Run), а коллекция сборок привязана к UI — добавляем через диспетчер.
            if (Dispatcher.UIThread.CheckAccess())
                await _instances.AddAsync(instance);
            else
                await Dispatcher.UIThread.InvokeAsync(async () => await _instances.AddAsync(instance));
            return instance;
        }
        catch
        {
            // Сборка ещё не добавлена в список — убираем недокачанные файлы.
            if (instance is not null)
            {
                try
                {
                    if (Directory.Exists(instance.GameRoot)) Directory.Delete(instance.GameRoot, true);
                }
                catch { /* файлы могут быть заняты — не мешаем основной ошибке */ }
            }
            throw;
        }
        finally
        {
            try { if (File.Exists(packPath)) File.Delete(packPath); }
            catch { /* кэш очистится потом */ }
        }
    }

    private string UniqueDirectoryName(string name, string id)
    {
        var directoryName = InstanceService.MakeDirectoryName(name, id);
        var suffix = 2;
        while (_instances.Instances.Any(i => string.Equals(i.DirectoryName, directoryName, StringComparison.OrdinalIgnoreCase)))
            directoryName = InstanceService.MakeDirectoryName(name, id) + "-" + suffix++;
        return directoryName;
    }

    private async Task<(LoaderKind Loader, string? Version)> ResolveLoaderAsync(
        Dictionary<string, string> dependencies,
        string mcVersion,
        CancellationToken ct)
    {
        if (dependencies.TryGetValue("neoforge", out var neo))
        {
            var version = string.IsNullOrWhiteSpace(neo) ? null : neo;
            if (version is null)
                version = (await _meta.GetNeoForgeSupportAsync(mcVersion, ct)).Version;
            if (string.IsNullOrWhiteSpace(version))
                throw new InvalidOperationException($"Для Minecraft {mcVersion} не удалось определить версию NeoForge.");
            return (LoaderKind.NeoForge, version);
        }

        if (dependencies.TryGetValue("forge", out var forge))
        {
            var version = string.IsNullOrWhiteSpace(forge) ? null : forge;
            if (version is null)
            {
                var support = await _meta.GetForgeSupportAsync(mcVersion, ct);
                version = support.Recommended ?? support.Latest ?? support.Version;
            }
            if (string.IsNullOrWhiteSpace(version))
                throw new InvalidOperationException($"Для Minecraft {mcVersion} не удалось определить версию Forge.");
            return (LoaderKind.Forge, version);
        }

        if (dependencies.TryGetValue("fabric-loader", out var fabric))
        {
            var version = string.IsNullOrWhiteSpace(fabric) ? null : fabric;
            if (version is null)
                version = (await _meta.GetFabricSupportAsync(mcVersion, ct)).LoaderVersion;
            if (string.IsNullOrWhiteSpace(version))
                throw new InvalidOperationException($"Для Minecraft {mcVersion} не удалось определить версию Fabric.");
            return (LoaderKind.Fabric, version);
        }

        if (dependencies.TryGetValue("quilt-loader", out var quilt))
        {
            var version = string.IsNullOrWhiteSpace(quilt) ? null : quilt;
            if (version is null)
                version = (await _meta.GetQuiltSupportAsync(mcVersion, ct)).LoaderVersion;
            if (string.IsNullOrWhiteSpace(version))
                throw new InvalidOperationException($"Для Minecraft {mcVersion} не удалось определить версию Quilt.");
            return (LoaderKind.Quilt, version);
        }

        return (LoaderKind.Vanilla, null);
    }

    private static string? NormalizeRelative(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        var normalized = path.Replace('\\', '/').TrimStart('/');
        if (normalized.Length == 0) return null;
        var parts = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Any(p => p == "..")) throw new InvalidOperationException("Модпак содержит недопустимый путь: " + path);
        return string.Join('/', parts);
    }

    private static void ExtractOverrides(string packPath, string gameRoot)
    {
        using var archive = ZipFile.OpenRead(packPath);
        foreach (var entry in archive.Entries)
        {
            var full = entry.FullName.Replace('\\', '/');
            string? prefix = null;
            if (full.StartsWith("overrides/", StringComparison.OrdinalIgnoreCase)) prefix = "overrides/";
            else if (full.StartsWith("client-overrides/", StringComparison.OrdinalIgnoreCase)) prefix = "client-overrides/";
            if (prefix is null) continue;

            var relative = full[prefix.Length..];
            if (string.IsNullOrWhiteSpace(relative) || full.EndsWith('/')) continue;
            var parts = relative.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || parts.Any(p => p == ".."))
                throw new InvalidOperationException("Модпак содержит недопустимый путь: " + entry.FullName);
            var target = Path.GetFullPath(Path.Combine(gameRoot, string.Join(Path.DirectorySeparatorChar, parts)));
            var rootFull = Path.GetFullPath(gameRoot);
            if (!target.StartsWith(rootFull + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Модпак содержит недопустимый путь: " + entry.FullName);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, true);
        }
    }

    private static MrpackIndex ReadIndex(string packPath)
    {
        using var archive = ZipFile.OpenRead(packPath);
        var entry = archive.GetEntry("modrinth.index.json")
                    ?? archive.Entries.FirstOrDefault(e => e.FullName.EndsWith("/modrinth.index.json", StringComparison.OrdinalIgnoreCase));
        if (entry is null) throw new InvalidDataException("в архиве нет modrinth.index.json");

        using var stream = entry.Open();
        using var doc = JsonDocument.Parse(stream);
        var root = doc.RootElement;
        var index = new MrpackIndex
        {
            Name = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null
        };

        if (root.TryGetProperty("dependencies", out var deps) && deps.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in deps.EnumerateObject())
            {
                if (property.Value.ValueKind == JsonValueKind.String)
                    index.Dependencies[property.Name] = property.Value.GetString() ?? string.Empty;
            }
        }

        if (root.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array)
        {
            foreach (var file in files.EnumerateArray())
            {
                if (file.ValueKind != JsonValueKind.Object) continue;
                var path = file.TryGetProperty("path", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
                if (string.IsNullOrWhiteSpace(path)) continue;

                var parsed = new MrpackFile
                {
                    Path = path,
                    FileSize = file.TryGetProperty("fileSize", out var fs) && fs.ValueKind == JsonValueKind.Number && fs.TryGetInt64(out var size) ? size : 0
                };
                if (file.TryGetProperty("hashes", out var hashes) && hashes.ValueKind == JsonValueKind.Object &&
                    hashes.TryGetProperty("sha1", out var sha1) && sha1.ValueKind == JsonValueKind.String)
                    parsed.Sha1 = sha1.GetString();
                if (file.TryGetProperty("env", out var env) && env.ValueKind == JsonValueKind.Object &&
                    env.TryGetProperty("client", out var client) && client.ValueKind == JsonValueKind.String)
                    parsed.Client = client.GetString() ?? "required";
                if (file.TryGetProperty("downloads", out var downloads) && downloads.ValueKind == JsonValueKind.Array)
                {
                    foreach (var url in downloads.EnumerateArray())
                        if (url.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(url.GetString()))
                            parsed.Downloads.Add(url.GetString()!);
                }
                index.Files.Add(parsed);
            }
        }

        return index;
    }

    private sealed class MrpackIndex
    {
        public string? Name { get; set; }
        public Dictionary<string, string> Dependencies { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<MrpackFile> Files { get; } = new();
    }

    private sealed class MrpackFile
    {
        public string Path { get; set; } = string.Empty;
        public string? Sha1 { get; set; }
        public string Client { get; set; } = "required";
        public long FileSize { get; set; }
        public List<string> Downloads { get; } = new();
    }
}
