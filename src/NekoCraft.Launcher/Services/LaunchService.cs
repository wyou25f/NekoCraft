using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

public sealed class GameExitedEventArgs : EventArgs
{
    public required GameInstance Instance { get; init; }
    public required int ExitCode { get; init; }
    public required string LogPath { get; init; }
    public required string Tail { get; init; }
}

public sealed class GameStartedEventArgs : EventArgs
{
    public required GameInstance Instance { get; init; }
    public required int ProcessId { get; init; }
}

public sealed class LaunchService
{
    private readonly AppPaths _paths;
    private readonly SettingsService _settings;
    private readonly InstanceService _instances;
    private readonly MinecraftMetaService _meta;
    private readonly JavaService _java;
    private readonly DownloadManager _downloads;
    private readonly GameConsoleService _console;
    private readonly AccountService _accounts;
    private readonly ConcurrentDictionary<string, RunningGame> _running = new();

    public LaunchService(
        AppPaths paths,
        SettingsService settings,
        InstanceService instances,
        MinecraftMetaService meta,
        JavaService java,
        DownloadManager downloads,
        GameConsoleService console,
        AccountService accounts)
    {
        _paths = paths;
        _settings = settings;
        _instances = instances;
        _meta = meta;
        _java = java;
        _downloads = downloads;
        _console = console;
        _accounts = accounts;
    }

    public event EventHandler<GameExitedEventArgs>? GameExited;
    public event EventHandler<GameStartedEventArgs>? GameStarted;
    public bool IsGameRunning => !_running.IsEmpty;
    public bool IsRunning(GameInstance instance) => _running.ContainsKey(instance.Id);

    public async Task<Process> LaunchAsync(GameInstance instance, string? quickPlayAddress = null)
    {
        if (IsRunning(instance))
            throw new LaunchException($"«{instance.Name}» уже запущен.");
        if (IsGameRunning)
            throw new LaunchException("Minecraft уже запущен из этого лаунчера. Закройте игру перед новым запуском.");

        Process? started = null;
        var job = new DownloadJob
        {
            Title = "Запуск Minecraft",
            Subtitle = $"{instance.Name} · {instance.FullVersionText}",
            Icon = DownloadIcon.Rocket
        };

        _console.AppendSystem(instance, $"Запуск · {instance.FullVersionText}");
        try
        {
            await _downloads.RunAsync(job, async ctx => started = await PrepareAndStartAsync(instance, quickPlayAddress, ctx));
        }
        catch (OperationCanceledException)
        {
            _console.AppendSystem(instance, "Запуск отменён");
            throw;
        }
        catch (Exception ex)
        {
            _console.AppendSystem(instance, "Ошибка запуска: " + Fmt.WithoutCodes(ex.Message));
            throw;
        }

        if (started is null) throw new LaunchException("Не удалось запустить Minecraft.");

        instance.LastPlayedUtc = DateTime.UtcNow;
        await _instances.SaveAsync();
        return started;
    }

    /// <summary>Ставит OptiFine без запуска игры — используется проверками и предустановкой.</summary>
    public async Task<string> EnsureOptiFineInstalledAsync(GameInstance instance)
    {
        if (instance.Loader != LoaderKind.OptiFine)
            throw new LaunchException("Сборка не использует OptiFine.");

        string? profileId = null;
        var job = new DownloadJob
        {
            Title = "Установка OptiFine",
            Subtitle = $"{instance.Name} · {instance.FullVersionText}",
            Icon = DownloadIcon.Rocket
        };

        await _downloads.RunAsync(job, async ctx =>
        {
            _instances.EnsureFolders(instance);
            var baseJson = await _meta.GetVersionJsonAsync(instance.MinecraftVersion, ctx.Token);
            ctx.SetPhase("Ищем Java для установщика…");
            var java = await _java.ResolveInstallerAsync(ctx.Token);
            await InstallOptiFineAsync(instance, baseJson, java, ctx);
            profileId = (await _meta.FindInstalledOptiFineAsync(instance, ctx.Token))?.Id;
        });

        return profileId
               ?? throw new LaunchException("OptiFine установлен, но профиль версии не найден.");
    }

    /// <summary>Ставит NeoForge без запуска игры — используется проверками.</summary>
    public async Task<string> EnsureNeoForgeInstalledAsync(GameInstance instance)
    {
        if (instance.Loader != LoaderKind.NeoForge)
            throw new LaunchException("Сборка не использует NeoForge.");

        string? profileId = null;
        var job = new DownloadJob
        {
            Title = "Установка NeoForge",
            Subtitle = $"{instance.Name} · {instance.FullVersionText}",
            Icon = DownloadIcon.Rocket
        };

        await _downloads.RunAsync(job, async ctx =>
        {
            _instances.EnsureFolders(instance);
            var baseJson = await _meta.GetVersionJsonAsync(instance.MinecraftVersion, ctx.Token);
            ctx.SetPhase("Ищем Java для установщика…");
            var java = await _java.ResolveInstallerAsync(ctx.Token);
            await InstallNeoForgeAsync(instance, baseJson, java, ctx);
            profileId = (await _meta.FindInstalledNeoForgeAsync(instance, ctx.Token))?.Id;
        });

        return profileId
               ?? throw new LaunchException("NeoForge установлен, но профиль версии не найден.");
    }

    /// <summary>Готовит Forge и кладёт OptiFine-мод в сборку без запуска игры — используется проверками.</summary>
    public async Task<string> EnsureForgeOptiFinePreparedAsync(GameInstance instance)
    {
        if (instance.Loader != LoaderKind.ForgeOptiFine)
            throw new LaunchException("Сборка не использует Forge + OptiFine.");

        string? modPath = null;
        var job = new DownloadJob
        {
            Title = "Подготовка Forge + OptiFine",
            Subtitle = $"{instance.Name} · {instance.FullVersionText}",
            Icon = DownloadIcon.Rocket
        };

        await _downloads.RunAsync(job, async ctx =>
        {
            _instances.EnsureFolders(instance);
            var baseJson = await _meta.GetVersionJsonAsync(instance.MinecraftVersion, ctx.Token);
            ctx.SetPhase("Ищем Java для установщика…");
            var java = await _java.ResolveInstallerAsync(ctx.Token);
            var forgeProfile = await _meta.FindInstalledForgeAsync(instance, ctx.Token);
            if (forgeProfile is null)
            {
                await InstallForgeAsync(instance, baseJson, java, ctx);
                forgeProfile = await _meta.FindInstalledForgeAsync(instance, ctx.Token)
                                ?? throw new LaunchException(
                                    "Forge установился не полностью: профиль версии не найден. Проверьте лог установки в meta\\logs.");
            }
            await EnsureOptiFineModAsync(instance, baseJson, java, ctx);
            var safeSpec = (instance.OptiFineVersion ?? string.Empty).Replace('/', '_');
            modPath = FindInstalledOptiFineMod(instance, safeSpec);
        });

        return modPath
               ?? throw new LaunchException("Forge подготовлен, но OptiFine-мод не найден в папке mods.");
    }

    private async Task<Process> PrepareAndStartAsync(GameInstance instance, string? quickPlayAddress, DownloadContext ctx)
    {
        _instances.EnsureFolders(instance);
        var baseJson = await _meta.GetVersionJsonAsync(instance.MinecraftVersion, ctx.Token);
        var requiredJava = baseJson["javaVersion"]?["majorVersion"]?.GetValue<int>() ?? 8;
        ctx.SetPhase("Ищем Java…");
        var java = await _java.ResolveAsync(_settings.EffectiveJava(instance), requiredJava, ctx.Token)
                   ?? throw new LaunchException("Java не найдена.");

        var layers = new List<ProfileLayer>();
        InstalledProfile? forgeProfile = null;

        if (instance.Loader is LoaderKind.Forge or LoaderKind.ForgeOptiFine)
        {
            forgeProfile = await _meta.FindInstalledForgeAsync(instance, ctx.Token);
            if (forgeProfile is null)
            {
                await InstallForgeAsync(instance, baseJson, java, ctx);
                forgeProfile = await _meta.FindInstalledForgeAsync(instance, ctx.Token)
                                ?? throw new LaunchException(
                                    "Forge установился не полностью: профиль версии не найден. Проверьте лог установки в meta\\logs.");
            }
            var profileJson = await _meta.ReadLocalProfileAsync(forgeProfile, ctx.Token);
            layers.Add(new ProfileLayer(profileJson, forgeProfile.Id, _paths.MetaRoot));
            if (instance.Loader == LoaderKind.ForgeOptiFine)
                await EnsureOptiFineModAsync(instance, baseJson, java, ctx);
        }
        else if (instance.Loader == LoaderKind.NeoForge)
        {
            var neoProfile = await _meta.FindInstalledNeoForgeAsync(instance, ctx.Token);
            if (neoProfile is null)
            {
                await InstallNeoForgeAsync(instance, baseJson, java, ctx);
                neoProfile = await _meta.FindInstalledNeoForgeAsync(instance, ctx.Token)
                             ?? throw new LaunchException(
                                 "NeoForge установился не полностью: профиль версии не найден. Проверьте лог установки в meta\\logs.");
            }
            var profileJson = await _meta.ReadLocalProfileAsync(neoProfile, ctx.Token);
            layers.Add(new ProfileLayer(profileJson, neoProfile.Id, _paths.MetaRoot));
        }
        else if (instance.Loader == LoaderKind.Fabric)
        {
            var loader = instance.LoaderVersion;
            var hasCachedProfile = !string.IsNullOrWhiteSpace(loader) && File.Exists(Path.Combine(
                _paths.VersionsRoot, MinecraftMetaService.FabricProfileId(instance.MinecraftVersion, loader),
                MinecraftMetaService.FabricProfileId(instance.MinecraftVersion, loader) + ".json"));

            if (string.IsNullOrWhiteSpace(loader) || !hasCachedProfile)
            {
                ctx.SetPhase("Проверяем поддержку Fabric…");
                FabricSupport support;
                try
                {
                    support = await _meta.GetFabricSupportAsync(instance.MinecraftVersion, ctx.Token);
                }
                catch (Exception ex) when (ex is not OperationCanceledException and not LaunchException)
                {
                    throw new LaunchException(
                        $"Не удалось проверить Fabric для Minecraft {instance.MinecraftVersion}: {Fmt.WithoutCodes(ex.Message)}", ex);
                }

                if (!support.IsSupported)
                    throw new LaunchException(
                        $"Fabric не поддерживает Minecraft {instance.MinecraftVersion}. " +
                        "Выберите Forge, OptiFine или Vanilla — эта сборка не сможет запуститься с Fabric.");
                loader = support.LoaderVersion!;
                if (!string.Equals(instance.LoaderVersion, loader, StringComparison.OrdinalIgnoreCase))
                {
                    instance.LoaderVersion = loader;
                    await _instances.SaveAsync();
                }
            }

            JsonObject profileJson;
            try
            {
                profileJson = await _meta.GetFabricProfileAsync(instance.MinecraftVersion, loader!, ctx.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not LaunchException)
            {
                throw new LaunchException(
                    $"Fabric не смог подготовить профиль для Minecraft {instance.MinecraftVersion}: {Fmt.WithoutCodes(ex.Message)}", ex);
            }
            var profileId = profileJson["id"]?.GetValue<string>() ?? MinecraftMetaService.FabricProfileId(instance.MinecraftVersion, loader!);
            layers.Add(new ProfileLayer(profileJson, profileId, _paths.MetaRoot));
        }
        else if (instance.Loader == LoaderKind.Quilt)
        {
            var loader = instance.LoaderVersion;
            var hasCachedProfile = !string.IsNullOrWhiteSpace(loader) && File.Exists(Path.Combine(
                _paths.VersionsRoot, MinecraftMetaService.QuiltProfileId(instance.MinecraftVersion, loader),
                MinecraftMetaService.QuiltProfileId(instance.MinecraftVersion, loader) + ".json"));

            if (string.IsNullOrWhiteSpace(loader) || !hasCachedProfile)
            {
                ctx.SetPhase("Проверяем поддержку Quilt…");
                QuiltSupport support;
                try
                {
                    support = await _meta.GetQuiltSupportAsync(instance.MinecraftVersion, ctx.Token);
                }
                catch (Exception ex) when (ex is not OperationCanceledException and not LaunchException)
                {
                    throw new LaunchException(
                        $"Не удалось проверить Quilt для Minecraft {instance.MinecraftVersion}: {Fmt.WithoutCodes(ex.Message)}", ex);
                }

                if (!support.IsSupported)
                    throw new LaunchException(
                        $"Quilt не поддерживает Minecraft {instance.MinecraftVersion}. " +
                        "Выберите Fabric, Forge, NeoForge, LiteLoader или Vanilla.");
                loader = support.LoaderVersion!;
                if (!string.Equals(instance.LoaderVersion, loader, StringComparison.OrdinalIgnoreCase))
                {
                    instance.LoaderVersion = loader;
                    await _instances.SaveAsync();
                }
            }

            JsonObject quiltProfile;
            try
            {
                quiltProfile = await _meta.GetQuiltProfileAsync(instance.MinecraftVersion, loader!, ctx.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not LaunchException)
            {
                throw new LaunchException(
                    $"Quilt не смог подготовить профиль для Minecraft {instance.MinecraftVersion}: {Fmt.WithoutCodes(ex.Message)}", ex);
            }
            var quiltId = quiltProfile["id"]?.GetValue<string>()
                          ?? MinecraftMetaService.QuiltProfileId(instance.MinecraftVersion, loader!);
            layers.Add(new ProfileLayer(quiltProfile, quiltId, _paths.MetaRoot));
        }
        else if (instance.Loader == LoaderKind.LiteLoader)
        {
            ctx.SetPhase("Готовим LiteLoader…");
            if (string.IsNullOrWhiteSpace(instance.LoaderVersion)
                && MinecraftMetaService.TryGetLiteLoaderBuild(instance.MinecraftVersion, out var liteBuild))
            {
                instance.LoaderVersion = liteBuild.Version;
                await _instances.SaveAsync();
            }

            JsonObject liteProfile;
            try
            {
                liteProfile = await _meta.GetLiteLoaderProfileAsync(instance.MinecraftVersion, ctx.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not LaunchException)
            {
                throw new LaunchException(
                    $"LiteLoader не смог подготовить профиль для Minecraft {instance.MinecraftVersion}: {Fmt.WithoutCodes(ex.Message)}", ex);
            }
            var liteId = liteProfile["id"]?.GetValue<string>() ?? "liteloader";
            layers.Add(new ProfileLayer(liteProfile, liteId, _paths.MetaRoot));
        }
        else if (instance.Loader == LoaderKind.OptiFine)
        {
            var optifineProfile = await _meta.FindInstalledOptiFineAsync(instance, ctx.Token);
            if (optifineProfile is null)
            {
                await InstallOptiFineAsync(instance, baseJson, java, ctx);
                optifineProfile = await _meta.FindInstalledOptiFineAsync(instance, ctx.Token)
                                  ?? throw new LaunchException(
                                      "OptiFine установился не полностью: профиль версии не найден. Проверьте лог установки в meta\\logs.");
            }
            var profileJson = await _meta.ReadLocalProfileAsync(optifineProfile, ctx.Token);
            layers.Add(new ProfileLayer(profileJson, optifineProfile.Id, _paths.MetaRoot));
        }

        _console.AppendSystem(instance, $"NekoCraft · {instance.FullVersionText} · Java {java.MajorVersion}");

        await AppendInheritedLayersAsync(layers, baseJson, instance.MinecraftVersion, ctx.Token);
        if (layers.Count == 0) throw new LaunchException("Не удалось собрать профиль версии Minecraft.");

        var launchId = layers[0].Id;
        var mainClass = layers.Select(l => l.Json["mainClass"]?.GetValue<string>())
            .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))
            ?? throw new LaunchException("В профиле версии нет mainClass.");
        var launchType = GetString(layers[^1].Json, "type") ?? "release";

        var features = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        var rawJvmArgs = new List<string>();
        var rawGameArgs = new List<string>();
        var libraries = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);

        foreach (var layer in Enumerable.Reverse(layers))
        {
            CollectArguments(layer.Json["arguments"]?["jvm"], rawJvmArgs, features);
            CollectArguments(layer.Json["arguments"]?["game"], rawGameArgs, features);
            var legacy = layer.Json["minecraftArguments"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(legacy))
                rawGameArgs.AddRange(CommandLine.Split(legacy));

            if (layer.Json["libraries"] is JsonArray libs)
            {
                foreach (var libNode in libs.OfType<JsonObject>())
                {
                    var name = GetString(libNode, "name");
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    if (!RulesAllow(libNode["rules"], features)) continue;
                    libraries[name] = libNode;
                }
            }
        }

        var downloadRequests = new List<DownloadRequest>();
        var downloadedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var classpath = new List<string>();
        var nativeFiles = new List<string>();
        long plannedBytes = 0;

        void AddDownload(DownloadRequest request)
        {
            if (downloadedPaths.Add(request.Destination))
            {
                downloadRequests.Add(request);
                plannedBytes += Math.Max(0, request.ExpectedSize ?? 0);
            }
        }

        // Клиент Minecraft.
        string? clientJar = null;
        var baseLayer = layers[^1];
        if (baseLayer.Json["downloads"]?["client"] is JsonObject client)
        {
            var path = Path.Combine(_paths.VersionsRoot, baseLayer.Id, baseLayer.Id + ".jar");
            clientJar = path;
            if (!File.Exists(path) || new FileInfo(path).Length == 0)
            {
                var url = GetString(client, "url");
                if (!string.IsNullOrWhiteSpace(url))
                {
                    AddDownload(new DownloadRequest(url, path, GetLong(client, "size"), GetString(client, "sha1")));
                }
            }
        }
        if (clientJar is not null && File.Exists(clientJar)) classpath.Add(clientJar);

        // Библиотеки и нативы.
        foreach (var library in libraries.Values)
        {
            CollectLibrary(library, downloadRequests, downloadedPaths, classpath, nativeFiles, ref plannedBytes);
        }

        // Ассеты.
        var assetIndex = baseLayer.Json["assetIndex"] as JsonObject;
        string? assetIndexId = null;
        DownloadRequest? assetIndexRequest = null;
        List<DownloadRequest> assetRequests = new();
        if (assetIndex is not null)
        {
            assetIndexId = GetString(assetIndex, "id");
            var indexFile = Path.Combine(_paths.AssetsRoot, "indexes", (assetIndexId ?? "legacy") + ".json");
            if (!File.Exists(indexFile))
            {
                var url = GetString(assetIndex, "url");
                if (!string.IsNullOrWhiteSpace(url))
                {
                    var size = GetLong(assetIndex, "size");
                    if (downloadedPaths.Add(indexFile))
                    {
                        assetIndexRequest = new DownloadRequest(url, indexFile, size, GetString(assetIndex, "sha1"));
                        downloadRequests.Add(assetIndexRequest);
                        plannedBytes += size;
                    }
                }
            }

            if (File.Exists(indexFile))
            {
                assetRequests = BuildAssetRequests(indexFile, ref plannedBytes);
            }
        }

        // Конфиг логов.
        string? logConfig = null;
        var logging = baseLayer.Json["logging"]?["client"] as JsonObject;
        if (logging is not null)
        {
            var logFile = logging["file"] as JsonObject;
            var logId = GetString(logFile, "id") ?? "client";
            logConfig = Path.Combine(_paths.AssetsRoot, "log_configs", logId);
            if (!File.Exists(logConfig))
            {
                var url = GetString(logFile, "url");
                if (!string.IsNullOrWhiteSpace(url))
                {
                    var size = GetLong(logFile, "size");
                    if (downloadedPaths.Add(logConfig))
                    {
                        downloadRequests.Add(new DownloadRequest(url, logConfig, size, GetString(logFile, "sha1")));
                        plannedBytes += size;
                    }
                }
            }
        }

        if (plannedBytes <= 0 && downloadRequests.Count == 0)
        {
            ctx.SetTotal(1);
            ctx.ReportDownloaded(1);
        }
        else if (plannedBytes > 0)
        {
            ctx.SetTotal(plannedBytes);
        }

        ctx.SetIndeterminate(false, downloadRequests.Count + assetRequests.Count > 0
            ? $"Скачивание файлов · {downloadRequests.Count + assetRequests.Count}"
            : "Проверяем ресурсы…");

        if (downloadRequests.Count > 0)
        {
            ctx.SetPhase($"Библиотеки и игра · {downloadRequests.Count} файлов");
            await ctx.DownloadManyAsync(downloadRequests);
        }

        // Индекс ресурсов мог только что скачаться — построим список файлов и докачаем их.
        if (assetIndexRequest is not null)
        {
            var indexFile = assetIndexRequest.Destination;
            if (File.Exists(indexFile))
            {
                var before = plannedBytes;
                assetRequests = BuildAssetRequests(indexFile, ref plannedBytes);
                var extra = plannedBytes - before;
                if (extra > 0) ctx.AddTotal(extra);
            }
        }

        if (assetRequests.Count > 0)
        {
            ctx.SetPhase($"Ресурсы Minecraft · {assetRequests.Count} файлов");
            await ctx.DownloadManyAsync(assetRequests);
        }

        // Нативы распаковываем в папку инстанса, чтобы сборки не блокировали друг друга.
        var nativesDir = Path.Combine(instance.GameRoot, "natives", SafeName(launchId));
        Directory.CreateDirectory(nativesDir);
        ctx.SetPhase("Распаковка нативных библиотек…");
        ExtractNatives(nativeFiles, nativesDir, ctx.Token);

        var classpathEntries = classpath
            .Where(File.Exists)
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (clientJar is not null && File.Exists(clientJar))
        {
            classpathEntries.RemoveAll(p => p.Equals(Path.GetFullPath(clientJar), StringComparison.OrdinalIgnoreCase));
            classpathEntries.Add(Path.GetFullPath(clientJar));
        }
        var classpathText = string.Join(Path.PathSeparator, classpathEntries);

        var account = _accounts.Active;
        if (account is null)
        {
            var fallbackName = _settings.SafeNickname();
            account = new Account { Kind = AccountKind.Offline, Name = fallbackName, Uuid = AccountService.OfflineUuid(fallbackName) };
        }
        if (account.Kind == AccountKind.Microsoft)
            await _accounts.EnsureMicrosoftTokenAsync(account, ct: ctx.Token);
        else if (account.Kind == AccountKind.ElyBy)
            await _accounts.EnsureElyByTokenAsync(account, force: true, ct: ctx.Token);

        var nickname = account.Name;
        var uuid = account.UuidWithDashes;
        var replacements = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["auth_player_name"] = nickname,
            ["version_name"] = launchId,
            ["game_directory"] = instance.GameRoot,
            ["assets_root"] = _paths.AssetsRoot,
            ["assets_index_name"] = assetIndexId ?? "legacy",
            ["auth_uuid"] = uuid,
            ["auth_access_token"] = account.ServerAccessToken,
            ["auth_session"] = account.ServerAccessToken,
            ["clientid"] = "",
            ["auth_xuid"] = account.ServerXuid,
            ["user_type"] = account.ServerUserType,
            ["version_type"] = launchType,
            ["natives_directory"] = nativesDir,
            ["launcher_name"] = "NekoCraft",
            ["launcher_version"] = "0.1.0",
            ["classpath"] = classpathText,
            ["classpath_separator"] = Path.PathSeparator.ToString(),
            ["library_directory"] = _paths.LibrariesRoot,
            ["user_properties"] = "{}",
            ["game_assets"] = Path.Combine(_paths.AssetsRoot, "virtual", "legacy")
        };

        var jvmArgs = new List<string>
        {
            $"-Xms{Math.Min(1024, Math.Max(512, _settings.EffectiveMemory(instance)))}M",
            $"-Xmx{Math.Max(512, _settings.EffectiveMemory(instance))}M"
        };
        jvmArgs.AddRange(CommandLine.Split(_settings.EffectiveJvmArgs(instance)));
        jvmArgs.AddRange(rawJvmArgs.Select(a => ReplacePlaceholders(a, replacements)));

        var hasClasspathArg = rawJvmArgs.Any(a =>
            a.Contains("${classpath}", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("-cp", StringComparison.OrdinalIgnoreCase) ||
            a.Equals("-classpath", StringComparison.OrdinalIgnoreCase));
        if (!hasClasspathArg)
        {
            jvmArgs.Add("-cp");
            jvmArgs.Add(classpathText);
        }

        if (!string.IsNullOrWhiteSpace(logConfig) && File.Exists(logConfig))
        {
            var argument = GetString(logging, "argument");
            if (string.IsNullOrWhiteSpace(argument)) argument = "-Dlog4j.configurationFile=${path}";
            jvmArgs.Add(ReplacePlaceholders(argument.Replace("${path}", logConfig), replacements));
        }

        jvmArgs.Add("-Dminecraft.launcher.brand=NekoCraft");
        jvmArgs.Add("-Dminecraft.launcher.version=0.1.0");
        jvmArgs.Add(mainClass);
        jvmArgs.AddRange(rawGameArgs.Select(a => ReplacePlaceholders(a, replacements)));

        if (!string.IsNullOrWhiteSpace(quickPlayAddress))
        {
            jvmArgs.Add("--quickPlayMultiplayer");
            jvmArgs.Add(quickPlayAddress.Trim());
        }

        var logPath = Path.Combine(instance.LogsDirectory, "latest.log");
        Directory.CreateDirectory(instance.LogsDirectory);
        var writer = new StreamWriter(new FileStream(logPath, FileMode.Create, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false))
        {
            AutoFlush = true
        };
        writer.WriteLine($"NekoCraft · {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        writer.WriteLine($"Instance: {instance.Name} ({instance.Id})");
        writer.WriteLine($"Minecraft: {instance.MinecraftVersion} · {instance.LoaderText}");
        writer.WriteLine($"Java: {java.Path} (major {java.MajorVersion})");
        writer.WriteLine($"Memory: {_settings.EffectiveMemory(instance)} MB");
        writer.WriteLine($"Native: {nativesDir}");
        writer.WriteLine($"Classpath entries: {classpath.Count(File.Exists)}");
        writer.WriteLine("Command: java " + string.Join(" ", jvmArgs.Select(QuoteForLog)));
        writer.WriteLine(new string('-', 72));

        var psi = new ProcessStartInfo
        {
            FileName = java.Path,
            WorkingDirectory = instance.GameRoot,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var arg in jvmArgs) psi.ArgumentList.Add(arg);

        Process process;
        try
        {
            process = Process.Start(psi) ?? throw new LaunchException("Windows не смогла запустить процесс Java.");
        }
        catch (Exception ex)
        {
            writer.Dispose();
            if (ex is LaunchException) throw;
            throw new LaunchException(
                $"Не удалось запустить Java: {ex.Message}\nПроверьте путь к Java в настройках.", ex);
        }

        process.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            SafeWrite(writer, e.Data);
            _console.Append(instance, e.Data);
        };
        process.ErrorDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            SafeWrite(writer, e.Data);
            _console.Append(instance, e.Data, isStderr: true);
        };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        ctx.SetPhase("Minecraft запускается…");
        await Task.Delay(1500, ctx.Token);
        if (process.HasExited)
        {
            var code = process.ExitCode;
            writer.Flush();
            writer.Dispose();
            var tail = Tail(logPath, 14);
            _console.AppendSystem(instance, $"Игра завершилась сразу после запуска · код {code}");
            throw new LaunchException(
                $"Minecraft завершился сразу после запуска (код {code}).\n\n{tail}");
        }

        var running = new RunningGame(instance, process, writer, logPath);
        _running[instance.Id] = running;
        process.EnableRaisingEvents = true;
        process.Exited += (_, _) => HandleExit(running);
        if (process.HasExited) HandleExit(running);

        _console.AppendSystem(instance, $"Игра запущена · PID {process.Id} · лог {logPath}");
        GameStarted?.Invoke(this, new GameStartedEventArgs { Instance = instance, ProcessId = process.Id });

        return process;
    }

    private void HandleExit(RunningGame running)
    {
        if (!running.TryFinish()) return;
        try
        {
            running.Process.WaitForExit();
            running.Writer.Flush();
            running.Writer.Dispose();
        }
        catch { /* ignored */ }
        _running.TryRemove(running.Instance.Id, out _);
        var code = running.Process.ExitCode;
        _console.AppendSystem(running.Instance, code == 0
            ? "Игра закрыта · код выхода 0"
            : $"Игра закрыта с ошибкой · код выхода {code}");
        var tail = Tail(running.LogPath, 12);
        GameExited?.Invoke(this, new GameExitedEventArgs
        {
            Instance = running.Instance,
            ExitCode = code,
            LogPath = running.LogPath,
            Tail = tail
        });
    }

    private async Task InstallForgeAsync(GameInstance instance, JsonObject baseJson, JavaRuntime java, DownloadContext ctx)
    {
        var forgeVersion = instance.LoaderVersion;
        if (string.IsNullOrWhiteSpace(forgeVersion))
        {
            ForgeSupport support;
            try
            {
                support = await _meta.GetForgeSupportAsync(instance.MinecraftVersion, ctx.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not LaunchException)
            {
                throw new LaunchException(
                    $"Не удалось проверить Forge для Minecraft {instance.MinecraftVersion}: {Fmt.WithoutCodes(ex.Message)}", ex);
            }
            forgeVersion = support.Version
                           ?? throw new LaunchException(
                               $"Forge не выпускался для Minecraft {instance.MinecraftVersion}. " +
                               "Выберите Vanilla, Fabric или OptiFine для этой версии игры.");
            instance.LoaderVersion = forgeVersion;
            await _instances.SaveAsync();
        }

        // Установщику Forge нужен базовый клиент в <meta>/versions.
        await EnsureBaseClientAsync(instance, baseJson, ctx, "Скачиваем базовый клиент для Forge…");

        Directory.CreateDirectory(_paths.MetaRoot);
        var profilesFile = Path.Combine(_paths.MetaRoot, "launcher_profiles.json");
        var iso = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
        var profiles = new JsonObject
        {
            ["profiles"] = new JsonObject
            {
                ["NekoCraft"] = new JsonObject
                {
                    ["name"] = "NekoCraft",
                    ["type"] = "custom",
                    ["created"] = iso,
                    ["lastUsed"] = iso,
                    ["lastVersionId"] = instance.MinecraftVersion,
                    ["gameDir"] = instance.GameRoot
                }
            },
            ["settings"] = new JsonObject
            {
                ["gameDir"] = instance.GameRoot,
                ["javaDir"] = java.Path,
                ["javaArgs"] = $"-Xmx{Math.Max(512, _settings.EffectiveMemory(instance))}M"
            },
            ["version"] = 3
        };
        await File.WriteAllTextAsync(profilesFile, profiles.ToJsonString(JsonFile.Options), ctx.Token);

        var installer = Path.Combine(_paths.InstallersRoot, $"forge-{instance.MinecraftVersion}-{forgeVersion}-installer.jar");
        if (!File.Exists(installer))
        {
            var url = _meta.ForgeInstallerUrl(instance.MinecraftVersion, forgeVersion);
            ctx.SetIndeterminate(true, "Скачиваем установщик Forge…");
            await ctx.DownloadFileAsync(url, installer);
        }

        var mc = instance.MinecraftVersion;
        var logDir = Path.Combine(_paths.MetaRoot, "logs");
        Directory.CreateDirectory(logDir);
        var logFile = Path.Combine(logDir, $"forge-{mc}-{forgeVersion}.log");
        ctx.SetIndeterminate(true, $"Устанавливаем Forge {forgeVersion}… Это может занять пару минут");

        var psi = new ProcessStartInfo
        {
            FileName = java.Path,
            WorkingDirectory = _paths.MetaRoot,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("-jar");
        psi.ArgumentList.Add(installer);
        psi.ArgumentList.Add("--installClient");
        psi.ArgumentList.Add(_paths.MetaRoot);

        using var process = Process.Start(psi)
                            ?? throw new LaunchException("Не удалось запустить установщик Forge.");
        var output = new StringBuilder();
        void Append(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            if (output.Length < 60_000)
            {
                output.AppendLine(line);
                try { File.AppendAllText(logFile, line + Environment.NewLine); } catch { /* ignored */ }
            }
        }
        process.OutputDataReceived += (_, e) => Append(e.Data);
        process.ErrorDataReceived += (_, e) => Append(e.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ctx.Token);
        timeout.CancelAfter(TimeSpan.FromMinutes(20));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(true); } catch { /* ignored */ }
            throw new LaunchException("Установка Forge отменена или заняла больше 20 минут.");
        }

        if (process.ExitCode != 0)
        {
            var tail = string.Join("\n", output.ToString().Split('\n').TakeLast(12));
            throw new LaunchException(
                $"Forge не установился (код {process.ExitCode}). Полный лог: {logFile}\n\n{Fmt.WithoutCodes(tail)}");
        }
    }

    private async Task InstallNeoForgeAsync(GameInstance instance, JsonObject baseJson, JavaRuntime java, DownloadContext ctx)
    {
        var mc = instance.MinecraftVersion;
        var neoVersion = instance.LoaderVersion;
        if (string.IsNullOrWhiteSpace(neoVersion))
        {
            NeoForgeSupport support;
            try
            {
                support = await _meta.GetNeoForgeSupportAsync(mc, ctx.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not LaunchException)
            {
                throw new LaunchException(
                    $"Не удалось проверить NeoForge для Minecraft {mc}: {Fmt.WithoutCodes(ex.Message)}", ex);
            }

            neoVersion = support.Version
                         ?? throw new LaunchException(
                             $"NeoForge не выпускал стабильную версию для Minecraft {mc}. " +
                             "Выберите Vanilla, Forge, Fabric или OptiFine для этой версии игры.");
            instance.LoaderVersion = neoVersion;
            await _instances.SaveAsync();
        }

        await EnsureBaseClientAsync(instance, baseJson, ctx, "Скачиваем базовый клиент для NeoForge…");

        Directory.CreateDirectory(_paths.MetaRoot);
        var profilesFile = Path.Combine(_paths.MetaRoot, "launcher_profiles.json");
        var iso = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
        var profiles = new JsonObject
        {
            ["profiles"] = new JsonObject
            {
                ["NekoCraft"] = new JsonObject
                {
                    ["name"] = "NekoCraft",
                    ["type"] = "custom",
                    ["created"] = iso,
                    ["lastUsed"] = iso,
                    ["lastVersionId"] = mc,
                    ["gameDir"] = instance.GameRoot
                }
            },
            ["settings"] = new JsonObject
            {
                ["gameDir"] = instance.GameRoot,
                ["javaDir"] = java.Path,
                ["javaArgs"] = $"-Xmx{Math.Max(512, _settings.EffectiveMemory(instance))}M"
            },
            ["version"] = 3
        };
        await File.WriteAllTextAsync(profilesFile, profiles.ToJsonString(JsonFile.Options), ctx.Token);

        var safeVersion = neoVersion.Replace('/', '_');
        var installer = Path.Combine(_paths.InstallersRoot, $"neoforge-{mc}-{safeVersion}-installer.jar");
        if (!File.Exists(installer))
        {
            ctx.SetIndeterminate(true, "Скачиваем установщик NeoForge…");
            await ctx.DownloadFileAsync(_meta.NeoForgeInstallerUrl(mc, neoVersion), installer);
        }

        var logDir = Path.Combine(_paths.MetaRoot, "logs");
        Directory.CreateDirectory(logDir);
        var logFile = Path.Combine(logDir, $"neoforge-{mc}-{safeVersion}.log");
        ctx.SetIndeterminate(true, $"Устанавливаем NeoForge {neoVersion}… Это может занять пару минут");

        var psi = new ProcessStartInfo
        {
            FileName = java.Path,
            WorkingDirectory = _paths.MetaRoot,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("-jar");
        psi.ArgumentList.Add(installer);
        psi.ArgumentList.Add("--installClient");
        psi.ArgumentList.Add(_paths.MetaRoot);

        using var process = Process.Start(psi)
                            ?? throw new LaunchException("Не удалось запустить установщик NeoForge.");
        var output = new StringBuilder();
        void Append(string? line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            if (output.Length < 60_000)
            {
                output.AppendLine(line);
                try { File.AppendAllText(logFile, line + Environment.NewLine); } catch { /* ignored */ }
            }
        }
        process.OutputDataReceived += (_, e) => Append(e.Data);
        process.ErrorDataReceived += (_, e) => Append(e.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ctx.Token);
        timeout.CancelAfter(TimeSpan.FromMinutes(20));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(true); } catch { /* ignored */ }
            throw new LaunchException("Установка NeoForge отменена или заняла больше 20 минут.");
        }

        if (process.ExitCode != 0)
        {
            var tail = string.Join("\n", output.ToString().Split('\n').TakeLast(12));
            throw new LaunchException(
                $"NeoForge не установился (код {process.ExitCode}). Полный лог: {logFile}\n\n{Fmt.WithoutCodes(tail)}");
        }
    }

    private async Task EnsureBaseClientAsync(GameInstance instance, JsonObject baseJson, DownloadContext ctx, string phase)
    {
        var mc = instance.MinecraftVersion;
        var clientPath = Path.Combine(_paths.VersionsRoot, mc, mc + ".jar");
        if (File.Exists(clientPath) && new FileInfo(clientPath).Length > 0) return;

        var client = baseJson["downloads"]?["client"] as JsonObject;
        var url = GetString(client, "url");
        if (string.IsNullOrWhiteSpace(url)) throw new LaunchException("У этой версии нет клиентского jar.");
        var size = GetLong(client, "size");
        ctx.AddTotal(size);
        ctx.SetPhase(phase);
        await ctx.DownloadFileAsync(url, clientPath, size, GetString(client, "sha1"));
    }

    private async Task EnsureOptiFineModAsync(GameInstance instance, JsonObject baseJson, JavaRuntime java, DownloadContext ctx)
    {
        var mc = instance.MinecraftVersion;
        var spec = instance.OptiFineVersion;
        if (string.IsNullOrWhiteSpace(spec))
        {
            OptiFineSupport support;
            try
            {
                support = await _meta.GetOptiFineSupportAsync(mc, ctx.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not LaunchException)
            {
                throw new LaunchException(
                    $"Не удалось проверить OptiFine для Minecraft {mc}: {Fmt.WithoutCodes(ex.Message)}", ex);
            }

            spec = support.Best?.Spec
                   ?? throw new LaunchException(
                       $"OptiFine не выпускался для Minecraft {mc}. " +
                       "Выберите Forge без OptiFine или другую версию игры.");
            instance.OptiFineVersion = spec;
            await _instances.SaveAsync();
        }

        var safeSpec = spec.Replace('/', '_');
        var existing = FindInstalledOptiFineMod(instance, safeSpec);
        if (existing is not null)
        {
            _console.AppendSystem(instance, $"OptiFine уже лежит в mods · {Path.GetFileName(existing)}");
            return;
        }

        // OptiFine умеет работать как Forge-мод: его jar содержит mods.toml и ITransformationService.
        await InstallOptiFineAsync(instance, baseJson, java, ctx, spec, updateLoaderVersion: false);

        existing = FindInstalledOptiFineMod(instance, safeSpec);
        if (existing is null)
        {
            var source = FindOptiFineLibraryJar(mc, safeSpec);
            if (source is null)
                throw new LaunchException(
                    "OptiFine установился, но его jar для Forge не найден в библиотеке лаунчера. " +
                    "Проверьте лог установки в meta\\logs.");
            Directory.CreateDirectory(instance.ModsDirectory);
            var target = Path.Combine(instance.ModsDirectory, $"OptiFine-{mc}_{safeSpec}.jar");
            File.Copy(source, target, true);
            existing = target;
        }

        _console.AppendSystem(instance, $"OptiFine добавлен как мод Forge · {Path.GetFileName(existing)}");
        ctx.SetPhase("OptiFine подключён к Forge");
    }

    private static string? FindInstalledOptiFineMod(GameInstance instance, string safeSpec)
    {
        if (!Directory.Exists(instance.ModsDirectory)) return null;
        try
        {
            return Directory.EnumerateFiles(instance.ModsDirectory, "OptiFine*.jar")
                .FirstOrDefault(file =>
                {
                    try
                    {
                        return new FileInfo(file).Length > 0
                               && Path.GetFileName(file).Contains(safeSpec, StringComparison.OrdinalIgnoreCase);
                    }
                    catch
                    {
                        return false;
                    }
                });
        }
        catch
        {
            return null;
        }
    }

    private string? FindOptiFineLibraryJar(string minecraftVersion, string safeSpec)
    {
        var directory = Path.Combine(_paths.LibrariesRoot, "optifine", "OptiFine", $"{minecraftVersion}_{safeSpec}");
        if (Directory.Exists(directory))
        {
            var exact = Directory.EnumerateFiles(directory, "*.jar").FirstOrDefault();
            if (exact is not null) return exact;
        }

        var root = Path.Combine(_paths.LibrariesRoot, "optifine");
        if (!Directory.Exists(root)) return null;
        try
        {
            return Directory.EnumerateFiles(root, "*.jar", SearchOption.AllDirectories)
                .FirstOrDefault(file =>
                    Path.GetFileName(file).Contains(safeSpec, StringComparison.OrdinalIgnoreCase)
                    || Path.GetFileName(file).Contains(minecraftVersion + "_" + safeSpec, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return null;
        }
    }

    private async Task InstallOptiFineAsync(GameInstance instance, JsonObject baseJson, JavaRuntime java, DownloadContext ctx,
        string? specOverride = null, bool updateLoaderVersion = true)
    {
        var mc = instance.MinecraftVersion;
        var spec = specOverride ?? instance.LoaderVersion;
        if (string.IsNullOrWhiteSpace(spec))
        {
            OptiFineSupport support;
            try
            {
                support = await _meta.GetOptiFineSupportAsync(mc, ctx.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not LaunchException)
            {
                throw new LaunchException(
                    $"Не удалось проверить OptiFine для Minecraft {mc}: {Fmt.WithoutCodes(ex.Message)}", ex);
            }

            if (support.Best is not { } best)
                throw new LaunchException(
                    $"OptiFine не выпускался для Minecraft {mc}. " +
                    "Выберите другую версию игры или используйте Forge/Fabric.");
            spec = best.Spec;
            if (updateLoaderVersion) instance.LoaderVersion = spec;
            else instance.OptiFineVersion = spec;
            await _instances.SaveAsync();
        }

        var safeSpec = spec.Replace('/', '_');
        var installer = Path.Combine(_paths.InstallersRoot, $"OptiFine_{mc}_{safeSpec}.jar");
        if (!File.Exists(installer))
        {
            ctx.SetIndeterminate(true, "Скачиваем установщик OptiFine…");
            await ctx.DownloadFileAsync(MinecraftMetaService.OptiFineInstallerUrl(mc, spec), installer);
        }

        await EnsureBaseClientAsync(instance, baseJson, ctx, "Скачиваем базовый клиент для OptiFine…");
        var baseVersionDir = Path.Combine(_paths.VersionsRoot, mc);
        var baseJsonPath = Path.Combine(baseVersionDir, mc + ".json");
        var clientPath = Path.Combine(baseVersionDir, mc + ".jar");
        if (!File.Exists(baseJsonPath) || !File.Exists(clientPath))
            throw new LaunchException("Для установки OptiFine нужны файлы базовой версии Minecraft.");

        var sandbox = Path.Combine(Path.GetTempPath(), "NekoCraft", "optifine", Guid.NewGuid().ToString("N"));
        var dotMinecraft = Path.Combine(sandbox, ".minecraft");
        var logDir = Path.Combine(_paths.MetaRoot, "logs");
        Directory.CreateDirectory(logDir);
        var logFile = Path.Combine(logDir, $"optifine-{mc}-{safeSpec}.log");

        try
        {
            var sandboxVersion = Path.Combine(dotMinecraft, "versions", mc);
            Directory.CreateDirectory(sandboxVersion);
            File.Copy(baseJsonPath, Path.Combine(sandboxVersion, mc + ".json"), true);
            File.Copy(clientPath, Path.Combine(sandboxVersion, mc + ".jar"), true);

            var iso = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
            var profiles = new JsonObject
            {
                ["profiles"] = new JsonObject
                {
                    ["NekoCraft"] = new JsonObject
                    {
                        ["name"] = "NekoCraft",
                        ["type"] = "custom",
                        ["created"] = iso,
                        ["lastUsed"] = iso,
                        ["lastVersionId"] = mc
                    }
                },
                ["settings"] = new JsonObject(),
                ["version"] = 3
            };
            await File.WriteAllTextAsync(
                Path.Combine(dotMinecraft, "launcher_profiles.json"),
                profiles.ToJsonString(JsonFile.Options), ctx.Token);

            if (File.Exists(logFile)) File.Delete(logFile);
            var display = LoaderKind.OptiFine.DisplayLoaderVersion(spec);
            ctx.SetIndeterminate(true, $"Устанавливаем {display}…");
            _console.AppendSystem(instance, $"Установка {display}…");

            var psi = new ProcessStartInfo
            {
                FileName = java.Path,
                WorkingDirectory = sandbox,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("-Djava.awt.headless=true");
            psi.ArgumentList.Add("-cp");
            psi.ArgumentList.Add(installer);
            psi.ArgumentList.Add("optifine.Installer");
            psi.Environment["APPDATA"] = sandbox;

            using var process = Process.Start(psi)
                                ?? throw new LaunchException("Не удалось запустить установщик OptiFine.");
            var output = new StringBuilder();
            void Append(string? line)
            {
                if (string.IsNullOrWhiteSpace(line)) return;
                if (output.Length < 80_000)
                {
                    output.AppendLine(line);
                    try { File.AppendAllText(logFile, line + Environment.NewLine); } catch { /* ignored */ }
                }
            }
            process.OutputDataReceived += (_, e) => Append(e.Data);
            process.ErrorDataReceived += (_, e) => Append(e.Data);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ctx.Token);
            timeout.CancelAfter(TimeSpan.FromMinutes(10));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(true); } catch { /* ignored */ }
                throw new LaunchException("Установка OptiFine отменена или заняла больше 10 минут.");
            }

            if (process.ExitCode != 0)
            {
                var tail = string.Join("\n", output.ToString().Split('\n').TakeLast(12));
                throw new LaunchException(
                    $"OptiFine не установился (код {process.ExitCode}). Полный лог: {logFile}\n\n{Fmt.WithoutCodes(tail)}");
            }

            var versionsRoot = Path.Combine(dotMinecraft, "versions");
            var installed = new List<(string Id, string Directory)>();
            if (Directory.Exists(versionsRoot))
            {
                foreach (var dir in Directory.EnumerateDirectories(versionsRoot))
                {
                    var id = Path.GetFileName(dir);
                    if (string.Equals(id, mc, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!id.Contains("OptiFine", StringComparison.OrdinalIgnoreCase)) continue;
                    var jsonPath = Path.Combine(dir, id + ".json");
                    if (!File.Exists(jsonPath)) continue;
                    try
                    {
                        var node = JsonNode.Parse(await File.ReadAllTextAsync(jsonPath, ctx.Token)) as JsonObject;
                        var inherits = node?["inheritsFrom"]?.GetValue<string>();
                        if (!string.Equals(inherits, mc, StringComparison.OrdinalIgnoreCase)) continue;
                        installed.Add((id, dir));
                    }
                    catch { /* повреждённый профиль пропускаем */ }
                }
            }

            if (installed.Count == 0)
            {
                var tail = string.Join("\n", output.ToString().Split('\n').TakeLast(12));
                throw new LaunchException(
                    $"OptiFine не создал профиль версии. Лог: {logFile}\n\n{Fmt.WithoutCodes(tail)}");
            }

            var expectedSuffix = MinecraftMetaService.OptiFineProfileSuffix(spec);
            var chosen = installed.FirstOrDefault(p => p.Id.Contains(expectedSuffix, StringComparison.OrdinalIgnoreCase));
            if (chosen.Id is null) chosen = installed[0];

            foreach (var profile in installed)
            {
                var destination = Path.Combine(_paths.VersionsRoot, profile.Id);
                CopyDirectory(profile.Directory, destination);
            }

            var librariesSource = Path.Combine(dotMinecraft, "libraries", "optifine");
            if (Directory.Exists(librariesSource))
                CopyDirectory(librariesSource, Path.Combine(_paths.LibrariesRoot, "optifine"));

            _console.AppendSystem(instance, $"OptiFine установлен · {chosen.Id}");
        }
        finally
        {
            try
            {
                if (Directory.Exists(sandbox)) Directory.Delete(sandbox, true);
            }
            catch { /* временную папку уберёт система */ }
        }
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(source, file);
            var target = Path.Combine(destination, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, true);
        }
    }

    private async Task AppendInheritedLayersAsync(List<ProfileLayer> layers, JsonObject baseJson, string mcVersion, CancellationToken ct)
    {
        var currentJson = baseJson;
        var currentId = mcVersion;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { mcVersion };
        layers.Add(new ProfileLayer(baseJson, currentId, _paths.MetaRoot));
        while (true)
        {
            var parent = currentJson["inheritsFrom"]?.GetValue<string>();
            if (string.IsNullOrWhiteSpace(parent) || !seen.Add(parent)) break;
            currentJson = await _meta.GetVersionJsonAsync(parent, ct);
            layers.Add(new ProfileLayer(currentJson, parent, _paths.MetaRoot));
            currentId = parent;
        }
        await Task.CompletedTask;
    }

    private List<DownloadRequest> BuildAssetRequests(string indexFile, ref long total)
    {
        var requests = new List<DownloadRequest>();
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(indexFile));
            if (!doc.RootElement.TryGetProperty("objects", out var objects)) return requests;
            foreach (var entry in objects.EnumerateObject())
            {
                var obj = entry.Value;
                var hash = obj.TryGetProperty("hash", out var h) ? h.GetString() : null;
                var size = obj.TryGetProperty("size", out var s) && s.TryGetInt64(out var n) ? n : 0;
                if (string.IsNullOrWhiteSpace(hash) || hash.Length < 2) continue;
                var dest = Path.Combine(_paths.AssetsRoot, "objects", hash[..2], hash);
                if (File.Exists(dest)) continue;
                requests.Add(new DownloadRequest(
                    $"https://resources.download.minecraft.net/{hash[..2]}/{hash}",
                    dest, size, hash));
                total += size;
            }
        }
        catch { /* индекс может быть повреждён */ }
        return requests;
    }

    private void CollectLibrary(
        JsonObject library,
        List<DownloadRequest> requests,
        HashSet<string> plannedPaths,
        List<string> classpath,
        List<string> natives,
        ref long plannedBytes)
    {
        var name = GetString(library, "name");
        if (string.IsNullOrWhiteSpace(name)) return;
        var parts = name.Split(':');
        if (parts.Length < 3) return;
        var group = parts[0];
        var artifact = parts[1];
        var version = parts[2];
        var classifierFromName = parts.Length > 3 ? parts[3].Split('@')[0] : null;
        var extension = name.Contains('@') ? name.Split('@')[^1] : "jar";
        var baseUrl = GetString(library, "url");
        if (string.IsNullOrWhiteSpace(baseUrl))
        {
            baseUrl = group.StartsWith("net.minecraftforge", StringComparison.OrdinalIgnoreCase) ||
                      group.StartsWith("cpw.mods", StringComparison.OrdinalIgnoreCase) ||
                      group.StartsWith("net.neoforged", StringComparison.OrdinalIgnoreCase)
                ? "https://maven.minecraftforge.net/"
                : "https://libraries.minecraft.net/";
        }
        baseUrl = baseUrl.TrimEnd('/') + "/";

        var downloads = library["downloads"] as JsonObject;
        var nativeTemplate = GetString(library["natives"] as JsonObject, "windows");
        var isModernNative = classifierFromName?.StartsWith("natives-", StringComparison.OrdinalIgnoreCase) == true;
        var isOldNative = !string.IsNullOrWhiteSpace(nativeTemplate);

        // Основной артефакт (нужен в classpath, кроме современных отдельных natives-артефактов).
        JsonObject? artifactObj = null;
        if (downloads?["artifact"] is JsonObject a) artifactObj = a;

        if (artifactObj is null && !isModernNative && !isOldNative && classifierFromName is not null)
        {
            // Библиотеки с явным classifier без natives обычно тоже часть classpath.
            artifactObj = null;
        }

        if (artifactObj is not null)
        {
            var path = GetString(artifactObj, "path");
            if (string.IsNullOrWhiteSpace(path))
                path = MavenPath(group, artifact, version, classifierFromName, extension);
            var dest = Path.Combine(_paths.LibrariesRoot, path.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(dest) && plannedPaths.Add(dest))
            {
                var url = GetString(artifactObj, "url");
                if (string.IsNullOrWhiteSpace(url)) url = baseUrl + path;
                requests.Add(new DownloadRequest(url, dest, GetLong(artifactObj, "size"), GetString(artifactObj, "sha1")));
                plannedBytes += GetLong(artifactObj, "size");
            }
            if (!isModernNative && !classpath.Contains(dest, StringComparer.OrdinalIgnoreCase))
                classpath.Add(dest);
        }
        else if (!isModernNative && !isOldNative && downloads is null)
        {
            // Maven-only библиотека без downloads (старые форматы).
            var path = MavenPath(group, artifact, version, classifierFromName, extension);
            var dest = Path.Combine(_paths.LibrariesRoot, path.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(dest) && plannedPaths.Add(dest))
            {
                requests.Add(new DownloadRequest(baseUrl + path, dest, null, null));
            }
            if (!classpath.Contains(dest, StringComparer.OrdinalIgnoreCase)) classpath.Add(dest);
        }

        // Нативные артефакты.
        JsonObject? nativeObj = null;
        if (isOldNative && downloads?["classifiers"] is JsonObject classifiers)
        {
            var classifier = nativeTemplate!.Replace("${arch}", Environment.Is64BitProcess ? "64" : "32");
            if (classifiers[classifier] is JsonObject nativeClassifier) nativeObj = nativeClassifier;
        }
        else if (isModernNative && artifactObj is not null)
        {
            nativeObj = artifactObj;
        }

        if (nativeObj is null) return;
        if (isModernNative)
        {
            var path = GetString(nativeObj, "path");
            if (string.IsNullOrWhiteSpace(path))
                path = MavenPath(group, artifact, version, classifierFromName, extension);
            var dest = Path.Combine(_paths.LibrariesRoot, path.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(dest) && plannedPaths.Add(dest))
            {
                var url = GetString(nativeObj, "url");
                if (string.IsNullOrWhiteSpace(url)) url = baseUrl + path;
                requests.Add(new DownloadRequest(url, dest, GetLong(nativeObj, "size"), GetString(nativeObj, "sha1")));
                plannedBytes += GetLong(nativeObj, "size");
            }
            if (!natives.Contains(dest, StringComparer.OrdinalIgnoreCase)) natives.Add(dest);
        }
        else if (isOldNative)
        {
            var path = GetString(nativeObj, "path");
            if (string.IsNullOrWhiteSpace(path))
            {
                var classifier = nativeTemplate!.Replace("${arch}", Environment.Is64BitProcess ? "64" : "32");
                path = MavenPath(group, artifact, version, classifier, "jar");
            }
            var dest = Path.Combine(_paths.LibrariesRoot, path.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(dest) && plannedPaths.Add(dest))
            {
                var url = GetString(nativeObj, "url");
                if (string.IsNullOrWhiteSpace(url)) url = baseUrl + path;
                requests.Add(new DownloadRequest(url, dest, GetLong(nativeObj, "size"), GetString(nativeObj, "sha1")));
                plannedBytes += GetLong(nativeObj, "size");
            }
            if (!natives.Contains(dest, StringComparer.OrdinalIgnoreCase)) natives.Add(dest);
        }
    }

    private static string MavenPath(string group, string artifact, string version, string? classifier, string ext)
    {
        var file = $"{artifact}-{version}" + (string.IsNullOrWhiteSpace(classifier) ? "" : "-" + classifier) + "." + ext;
        return $"{group.Replace('.', '/')}/{artifact}/{version}/{file}";
    }

    private static void ExtractNatives(IReadOnlyList<string> archives, string nativesDir, CancellationToken ct)
    {
        Directory.CreateDirectory(nativesDir);
        foreach (var archive in archives.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var zip = System.IO.Compression.ZipFile.OpenRead(archive);
                foreach (var entry in zip.Entries)
                {
                    ct.ThrowIfCancellationRequested();
                    if (string.IsNullOrEmpty(entry.Name)) continue;
                    if (entry.FullName.StartsWith("META-INF/", StringComparison.OrdinalIgnoreCase)) continue;
                    var relative = entry.FullName.Replace('/', Path.DirectorySeparatorChar);
                    var dest = Path.GetFullPath(Path.Combine(nativesDir, relative));
                    if (!dest.StartsWith(Path.GetFullPath(nativesDir), StringComparison.OrdinalIgnoreCase)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    if (File.Exists(dest) && entry.Length == new FileInfo(dest).Length) continue;
                    entry.ExtractToFile(dest, true);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Один битый натив не должен срывать запуск.
            }
        }
    }

    private static void CollectArguments(JsonNode? arguments, List<string> target, Dictionary<string, bool> features)
    {
        if (arguments is not JsonArray array) return;
        foreach (var node in array)
        {
            if (node is JsonValue value && value.TryGetValue<string>(out var text))
            {
                if (!string.IsNullOrWhiteSpace(text)) target.Add(text);
                continue;
            }
            if (node is not JsonObject obj) continue;
            if (!RulesAllow(obj["rules"], features)) continue;
            CollectArgumentValue(obj["value"], target);
        }
    }

    private static void CollectArgumentValue(JsonNode? node, List<string> target)
    {
        if (node is JsonValue v && v.TryGetValue<string>(out var text))
        {
            if (!string.IsNullOrWhiteSpace(text)) target.Add(text);
        }
        else if (node is JsonArray arr)
        {
            foreach (var item in arr)
            {
                if (item is JsonValue iv && iv.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s))
                    target.Add(s);
            }
        }
    }

    private static bool RulesAllow(JsonNode? rulesNode, IReadOnlyDictionary<string, bool> features)
    {
        if (rulesNode is not JsonArray rules || rules.Count == 0) return true;
        var allowed = false;
        foreach (var node in rules.OfType<JsonObject>())
        {
            if (!RuleMatches(node, features)) continue;
            var action = GetString(node, "action");
            allowed = string.Equals(action, "allow", StringComparison.OrdinalIgnoreCase);
        }
        return allowed;
    }

    private static bool RuleMatches(JsonObject rule, IReadOnlyDictionary<string, bool> features)
    {
        if (rule["os"] is JsonObject os)
        {
            var name = GetString(os, "name");
            if (!string.IsNullOrWhiteSpace(name) && !name.Equals("windows", StringComparison.OrdinalIgnoreCase))
                return false;
            var arch = GetString(os, "arch");
            if (!string.IsNullOrWhiteSpace(arch))
            {
                var current = RuntimeInformation.ProcessArchitecture switch
                {
                    Architecture.X64 => "x86_64",
                    Architecture.X86 => "x86",
                    Architecture.Arm64 => "arm64",
                    Architecture.Arm => "arm",
                    _ => ""
                };
                if (!arch.Equals(current, StringComparison.OrdinalIgnoreCase) &&
                    !(arch == "x86" && current == "x86_64"))
                    return false;
            }
        }

        if (rule["features"] is JsonObject featureRules)
        {
            foreach (var feature in featureRules)
            {
                var expected = feature.Value?.GetValue<bool>() ?? false;
                var actual = features.GetValueOrDefault(feature.Key, false);
                if (expected != actual) return false;
            }
        }

        return true;
    }

    private static string ReplacePlaceholders(string value, IReadOnlyDictionary<string, string> replace)
    {
        foreach (var pair in replace)
            value = value.Replace("${" + pair.Key + "}", pair.Value, StringComparison.OrdinalIgnoreCase);
        return value;
    }

    private static string SafeName(string value)
    {
        var clean = new string(value.Where(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.').ToArray());
        return clean.Length == 0 ? "version" : clean;
    }

    private static string QuoteForLog(string value)
        => value.Contains(' ') ? "\"" + value.Replace("\"", "\\\"") + "\"" : value;

    private static string Tail(string path, int lines)
    {
        try
        {
            var all = File.ReadAllLines(path);
            return string.Join("\n", all.TakeLast(lines));
        }
        catch { return string.Empty; }
    }

    private static void SafeWrite(TextWriter writer, string line)
    {
        try { lock (writer) writer.WriteLine(line); }
        catch { /* процесс мог завершиться */ }
    }

    private static string? GetString(JsonObject? obj, string key)
        => obj?[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static long GetLong(JsonObject? obj, string key)
        => obj?[key] is JsonValue v && v.TryGetValue<long>(out var n) ? n : 0;

    private sealed record ProfileLayer(JsonObject Json, string Id, string Root);

    private sealed class RunningGame
    {
        private int _finished;
        public RunningGame(GameInstance instance, Process process, StreamWriter writer, string logPath)
        {
            Instance = instance;
            Process = process;
            Writer = writer;
            LogPath = logPath;
        }
        public GameInstance Instance { get; }
        public Process Process { get; }
        public StreamWriter Writer { get; }
        public string LogPath { get; }
        public bool TryFinish() => Interlocked.Exchange(ref _finished, 1) == 0;
    }
}

internal static class CommandLine
{
    public static List<string> Split(string? value)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(value)) return result;
        var current = new StringBuilder();
        var inQuotes = false;
        var quote = '\0';
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if ((c == '"' || c == '\'') && (inQuotes == false || quote == c))
            {
                if (!inQuotes)
                {
                    inQuotes = true;
                    quote = c;
                }
                else
                {
                    inQuotes = false;
                    quote = '\0';
                }
                continue;
            }
            if (c == '\\' && i + 1 < value.Length && (value[i + 1] == '"' || value[i + 1] == '\''))
            {
                current.Append(value[++i]);
                continue;
            }
            if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (current.Length > 0)
                {
                    result.Add(current.ToString());
                    current.Clear();
                }
                continue;
            }
            current.Append(c);
        }
        if (current.Length > 0) result.Add(current.ToString());
        return result;
    }
}
