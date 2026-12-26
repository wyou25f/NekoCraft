using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

/// <summary>Режим разработчика: --selftest [log] проверяет API, загрузку, создание и удаление сборки.</summary>
public static class SelfTestRunner
{
    public static async Task<int> RunAsync(MainWindow window, string[] args)
    {
        var services = window.Services;
        var log = new List<string>();
        var failed = 0;
        var previousSelection = services.Instances.Selected;
        GameInstance? temp = null;

        window.Hide();

        async Task Check(string name, Func<Task<string>> body)
        {
            var started = DateTime.UtcNow;
            try
            {
                var detail = await body();
                var elapsed = (DateTime.UtcNow - started).TotalMilliseconds;
                log.Add($"PASS  {name,-18} {elapsed,7:0} ms  {detail}");
            }
            catch (Exception ex)
            {
                failed++;
                log.Add($"FAIL  {name,-18} {Fmt.WithoutCodes(ex.Message)}");
            }
        }

        log.Add($"NekoCraft self-test · {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        log.Add($"data: {services.Paths.Root}");

        await Check("minecraft-manifest", async () =>
        {
            var releases = await services.Meta.GetReleasesAsync();
            if (releases.Count == 0) throw new InvalidOperationException("Список версий пуст.");
            return $"release {releases[0].Id}, всего {releases.Count}";
        });

        await Check("fabric-loader", async () =>
        {
            var loader = await services.Meta.GetFabricLoaderVersionAsync("1.21.4");
            return $"1.21.4 → Fabric {loader}";
        });

        await Check("forge-promotions", async () =>
        {
            var promo = await services.Meta.GetForgePromotionsForAsync("1.20.1");
            if (promo is null) throw new InvalidOperationException("Forge не вернул версии для 1.20.1.");
            return $"1.20.1 → recommended {promo.Recommended ?? "—"}, latest {promo.Latest ?? "—"}";
        });

        await Check("loader-availability", async () =>
        {
            var old = await services.Meta.GetLoaderAvailabilityAsync("1.12.2");
            var fabricOld = old.Get(LoaderKind.Fabric);
            if (fabricOld.IsAvailable)
                throw new InvalidOperationException("Fabric ошибочно доступен для 1.12.2.");
            var forgeOld = old.Get(LoaderKind.Forge);
            if (!forgeOld.IsAvailable)
                throw new InvalidOperationException("Forge должен быть доступен для 1.12.2: " + forgeOld.StatusText);
            var optifineOld = old.Get(LoaderKind.OptiFine);
            if (!optifineOld.IsAvailable)
                throw new InvalidOperationException("OptiFine должен быть доступен для 1.12.2: " + optifineOld.StatusText);

            var modern = await services.Meta.GetLoaderAvailabilityAsync("1.21.4");
            if (!modern.Get(LoaderKind.Fabric).IsAvailable)
                throw new InvalidOperationException("Fabric должен быть доступен для 1.21.4: " + modern.Get(LoaderKind.Fabric).StatusText);

            return $"1.12.2 → Forge {forgeOld.Version}, {optifineOld.VersionLabel}; Fabric скрыт ({fabricOld.Reason})";
        });

        await Check("loader-neoforge", async () =>
        {
            var legacy = await services.Meta.GetNeoForgeSupportAsync("1.20.1");
            if (!legacy.IsSupported || !legacy.IsLegacy)
                throw new InvalidOperationException("NeoForge для 1.20.1 должен быть доступен как legacy-форк.");
            var modern = await services.Meta.GetNeoForgeSupportAsync("1.21.1");
            if (!modern.IsSupported || modern.IsLegacy)
                throw new InvalidOperationException("NeoForge для 1.21.1 должен быть доступен как современная сборка.");
            foreach (var v in new[] { legacy.Version, modern.Version })
            {
                if (v is not null && (v.Contains("beta", StringComparison.OrdinalIgnoreCase)
                                      || v.Contains("alpha", StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException("Выбрана нестабильная версия NeoForge: " + v);
            }

            var avail = await services.Meta.GetLoaderAvailabilityAsync("1.21.1");
            if (!avail.Get(LoaderKind.NeoForge).IsAvailable)
                throw new InvalidOperationException("NeoForge отсутствует в списке доступных загрузчиков 1.21.1.");

            var comboAvail = await services.Meta.GetLoaderAvailabilityAsync("1.20.1");
            var combo = comboAvail.Get(LoaderKind.ForgeOptiFine);
            if (!combo.IsAvailable)
                throw new InvalidOperationException("Forge + OptiFine недоступен для 1.20.1: " + combo.StatusText);

            var betaOnly = await services.Meta.GetNeoForgeSupportAsync("26.4");
            if (betaOnly.Version is { } betaV && (betaV.Contains("beta", StringComparison.OrdinalIgnoreCase)
                                                  || betaV.Contains("alpha", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Для 26.4 выдана preview-сборка NeoForge как стабильная.");
            return $"1.20.1 → {legacy.Version} (legacy); 1.21.1 → {modern.Version}; combo → {combo.VersionLabel}; 26.4 → {(betaOnly.IsSupported ? betaOnly.Version : "нет стабильной")}";
        });

        await Check("optifine-meta", async () =>
        {
            var support = await services.Meta.GetOptiFineSupportAsync("1.20.1");
            if (support.Stable is not { } stable)
                throw new InvalidOperationException("OptiFine не вернул стабильную сборку для 1.20.1.");
            if (stable.IsPreview)
                throw new InvalidOperationException("Стабильная сборка помечена как preview.");
            var url = MinecraftMetaService.OptiFineInstallerUrl("1.20.1", stable.Spec);
            if (!url.Contains(stable.Type, StringComparison.Ordinal) ||
                !url.Contains(stable.Patch, StringComparison.Ordinal))
                throw new InvalidOperationException("URL установщика OptiFine собран неверно: " + url);
            return $"1.20.1 → {stable.DisplayName} ({stable.Spec}), {url}";
        });

        await Check("console-buffer", async () =>
        {
            var probe = new GameInstance { Name = "Console probe", MinecraftVersion = "1.21.4" };
            services.Console.AppendSystem(probe, "NekoCraft console self-test");
            services.Console.Append(probe, "[12:00:00] [main/ERROR]: synthetic failure");
            var lines = services.Console.Snapshot(probe.Id);
            if (lines.Count != 2) throw new InvalidOperationException($"Ожидалось 2 строки, получено {lines.Count}.");
            if (lines[1].Kind != ConsoleLineKind.Error)
                throw new InvalidOperationException("Строка с ERROR не распознана как ошибка.");
            services.Console.Clear(probe.Id);
            if (services.Console.Snapshot(probe.Id).Count != 0)
                throw new InvalidOperationException("Консоль не очистилась.");
            return "system + error классифицированы, очистка работает";
        });

        await Check("java-detect", async () =>
        {
            var runtimes = await services.Java.DetectAsync(true);
            if (runtimes.Count == 0) throw new InvalidOperationException("Java не найдена.");
            var resolved = await services.Java.ResolveAsync(null, 21);
            if (resolved is null) throw new InvalidOperationException("Не удалось подобрать Java 21.");
            return $"{runtimes.Count} шт., для 1.21.4 → {resolved.DisplayName}";
        });

        await Check("news", async () =>
        {
            var news = await services.News.GetNewsAsync(true);
            if (news.Count == 0) throw new InvalidOperationException("Новости не загрузились.");
            return $"{news.Count} материалов, первый: {news[0].Title}";
        });

        await Check("server-ping", async () =>
        {
            // Публичные серверы иногда рвут соединение при частых проверках —
            // пробуем несколько, чтобы тест проверял наш ping, а не лимиты Hypixel.
            var failures = new List<string>();
            foreach (var address in new[] { "play.cubecraft.net", "mc.hypixel.net" })
            {
                for (var attempt = 0; attempt < 2; attempt++)
                {
                    var status = await services.Ping.PingAsync(address);
                    if (status.State == ServerState.Online)
                        return $"{address} · online {status.Online}/{status.Max}, {status.Latency} мс";
                    failures.Add($"{address}: {status.Error}");
                    await Task.Delay(400);
                }
            }
            throw new InvalidOperationException("Серверы не ответили: " + string.Join("; ", failures));
        });

        await Check("modrinth-search", async () =>
        {
            var result = await services.Modrinth.SearchAsync(new ModrinthSearchQuery
            {
                Query = "sodium",
                Kind = CatalogKind.Mod,
                GameVersion = "1.21.4",
                Loader = LoaderKind.Fabric,
                Limit = 5
            });
            if (result.Hits.Count == 0) throw new InvalidOperationException("Поиск Modrinth пуст.");
            return $"{result.TotalHits} совпадений, первый: {result.Hits[0].Title}";
        });

        await Check("minecraft-inside", async () =>
        {
            var section = await services.MinecraftInside.SearchAsync(new ModrinthSearchQuery { Query = string.Empty, Kind = CatalogKind.Mod, Limit = 18 });
            if (section.Hits.Count == 0) throw new InvalidOperationException("Каталог Minecraft Inside пуст.");
            var search = await services.MinecraftInside.SearchAsync(new ModrinthSearchQuery { Query = "jei", Kind = CatalogKind.Mod, Limit = 18 });
            if (search.Hits.Count == 0) throw new InvalidOperationException("Поиск Minecraft Inside пуст.");
            var first = search.Hits[0];
            return $"раздел {section.Hits.Count}, поиск {search.Hits.Count}, первая: {first.Title} ({first.Author})";
        });

        await Check("skins-catalog", async () =>
        {
            if (!services.SkinCatalog.IsConfigured) return "источник скинов не настроен (пропуск)";
            var catalog = await services.SkinCatalog.LoadAsync();
            if (catalog.Skins.Count == 0 && catalog.Capes.Count == 0)
                throw new InvalidOperationException("Каталог скинов пуст.");
            await services.SkinCatalog.FillPreviewsAsync(catalog, CancellationToken.None);
            var skinsWithPreview = catalog.Skins.Count(s => s.HasPreview);
            var capesWithPreview = catalog.Capes.Count(c => c.HasPreview);
            return $"{catalog.Skins.Count} скинов (превью {skinsWithPreview}), {catalog.Capes.Count} плащей (превью {capesWithPreview})" +
                   (services.SkinCatalog.LoadedFromCache ? " · из кэша" : "");
        });

        await Check("neko-id", async () =>
        {
            var path = services.Paths.NekoIdFile;
            var hadFile = File.Exists(path);
            var backup = hadFile ? await File.ReadAllBytesAsync(path) : null;
            try
            {
                var svc = new NekoIdService(services.Paths, services.GitHub, services.Accounts, useCloud: false);
                var id = "st_" + Guid.NewGuid().ToString("N")[..8];
                const string pass = "neko-pass-1";
                var account = await svc.RegisterAsync(id, pass, "offline", "Tester");
                // Новый формат должен совпадать с сайтом SkinNeko: PBKDF2-HMAC-SHA256, 150 000 итераций, соль — UTF-8 hex-строки.
                if (!NekoIdService.IsCloudCompatible(account) || account.PasswordIterations != NekoIdService.CloudPbkdf2Iterations ||
                    (account.PasswordSalt?.Length ?? 0) != 32 || (account.PasswordHash?.Length ?? 0) != 64)
                    throw new InvalidOperationException("Хэш NekoID создан не в облачном формате PBKDF2-SHA256/150000.");
                var expected = Convert.ToHexString(Rfc2898DeriveBytes.Pbkdf2(
                    Encoding.UTF8.GetBytes(pass), Encoding.UTF8.GetBytes(account.PasswordSalt!), 150_000,
                    HashAlgorithmName.SHA256, 32)).ToLowerInvariant();
                if (!string.Equals(expected, account.PasswordHash, StringComparison.Ordinal))
                    throw new InvalidOperationException("Облачный PBKDF2-хэш NekoID не совпал с эталонным (сайт SkinNeko его не примет).");
                await svc.SignOutAsync();
                account = await svc.SignInAsync(id, pass);
                var rejectedWrong = false;
                try { await svc.SignInAsync(id, "wrong-pass"); }
                catch (InvalidOperationException) { rejectedWrong = true; }
                if (!rejectedWrong) throw new InvalidOperationException("Неверный пароль NekoID был принят.");
                account = await svc.SignInOrLinkGitHubAsync("st_gh_" + Guid.NewGuid().ToString("N")[..6]);
                var ms = new Account { Kind = AccountKind.Microsoft, Name = "NekoTester", Uuid = Guid.NewGuid().ToString("N") };
                account = await svc.SignInOrLinkMicrosoftAsync(ms);
                if (!account.HasGitHub || !account.HasMicrosoft || account.Mode != "online" || !account.HasPassword)
                    throw new InvalidOperationException("Привязки NekoID сохранились не полностью.");
                await svc.UnlinkMicrosoftAsync(account);
                if (account.Mode != "offline" || account.HasMicrosoft)
                    throw new InvalidOperationException("Отвязка Microsoft не переключила режим в offline.");
                await svc.LoadAsync();
                if (!svc.Accounts.Any(a => a.Id == id && a.HasGitHub && !a.HasMicrosoft))
                    throw new InvalidOperationException("NekoID не перечитался с диска.");

                // Миграция старого локального аккаунта (120 000 итераций, сырая соль) в облачный формат при входе.
                var legacyId = "lg_" + Guid.NewGuid().ToString("N")[..8];
                var legacySalt = RandomNumberGenerator.GetBytes(16);
                var legacyHash = Convert.ToHexString(Rfc2898DeriveBytes.Pbkdf2(
                    Encoding.UTF8.GetBytes(pass), legacySalt, 120_000, HashAlgorithmName.SHA256, 32));
                await JsonFile.WriteAsync(path, new NekoIdState
                {
                    SchemaVersion = 1,
                    Accounts = new List<NekoIdAccount>
                    {
                        new() { Id = legacyId, Nick = "", Mode = "offline", PasswordSalt = Convert.ToHexString(legacySalt), PasswordHash = legacyHash, CreatedUtc = DateTime.UtcNow }
                    }
                });
                var legacySvc = new NekoIdService(services.Paths, services.GitHub, services.Accounts, useCloud: false);
                await legacySvc.LoadAsync();
                var migrated = await legacySvc.SignInAsync(legacyId, pass);
                if (!NekoIdService.IsCloudCompatible(migrated) || migrated.PasswordHash == legacyHash)
                    throw new InvalidOperationException("Старый хэш NekoID не мигрировал в облачный формат PBKDF2 при входе.");
                return "регистрация, облачный PBKDF2 (150k), пароль, миграция старого хэша, GitHub, Microsoft, отвязка";
            }
            finally
            {
                if (hadFile) await File.WriteAllBytesAsync(path, backup!);
                else if (File.Exists(path)) File.Delete(path);
            }
        });

        await Check("instance-create", async () =>
        {
            var loader = await services.Meta.GetFabricLoaderVersionAsync("1.21.4");
            temp = new GameInstance
            {
                Name = "NekoCraft SelfTest",
                MinecraftVersion = "1.21.4",
                Loader = LoaderKind.Fabric,
                LoaderVersion = loader,
                IconStyle = 3,
                Note = "Временная сборка для проверки лаунчера."
            };
            await services.Instances.AddAsync(temp);
            if (!Directory.Exists(temp.ModsDirectory))
                throw new InvalidOperationException("Папки сборки не созданы.");
            return $"{temp.Name} · {temp.FullVersionText} · {temp.DirectoryName}";
        });

        ModrinthVersionFile? file = null;
        await Check("modrinth-file", async () =>
        {
            if (temp is null) throw new InvalidOperationException("Нет временной сборки.");
            file = await services.Modrinth.GetBestFileAsync("AANobbMI", temp, CatalogKind.Mod);
            return $"{file.FileName} · {file.SizeText} · {file.VersionNumber}";
        });

        await Check("mod-download", async () =>
        {
            if (temp is null || file is null) throw new InvalidOperationException("Нет файла для загрузки.");
            var destination = ModrinthService.InstallPath(temp, CatalogKind.Mod, file.FileName);
            var job = new DownloadJob
            {
                Title = "Self-test",
                Subtitle = "Sodium",
                Icon = DownloadIcon.Mod
            };
            await services.Downloads.RunAsync(job, async ctx =>
            {
                ctx.SetPhase("Скачиваем Sodium…");
                await ctx.DownloadFileAsync(file.Url, destination, file.Size, file.Sha1);
            });
            var info = new FileInfo(destination);
            if (!info.Exists) throw new InvalidOperationException("Файл не появился на диске.");
            if (file.Size > 0 && info.Length != file.Size)
                throw new InvalidOperationException($"Размер {info.Length} вместо {file.Size}.");
            return $"{file.FileName} · {Fmt.Bytes(info.Length)} · SHA-1 проверен";
        });

        await Check("duplicate-detect", async () =>
        {
            if (temp is null || file is null) throw new InvalidOperationException("Нет файла для проверки дублей.");
            var found = ModrinthService.FindExistingCopy(temp, CatalogKind.Mod, file.FileName);
            if (found is null)
                throw new InvalidOperationException("Установленный мод не найден в папке mods сборки.");
            if (!string.Equals(Path.GetFileName(found), file.FileName, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Найден файл с другим именем: " + found);
            if (ModrinthService.FindExistingCopy(temp, CatalogKind.ResourcePack, file.FileName) is not null)
                throw new InvalidOperationException("Мод ошибочно найден среди ресурспаков.");
            if (ModrinthService.FindExistingCopy(temp, CatalogKind.Mod, "definitely-not-installed.jar") is not null)
                throw new InvalidOperationException("Найден несуществующий файл.");
            return $"дубль распознан в папке mods: {Path.GetFileName(found)}";
        });

        await Check("instance-delete", async () =>
        {
            if (temp is null) throw new InvalidOperationException("Нет временной сборки.");
            var folder = temp.GameRoot;
            await services.Instances.DeleteAsync(temp);
            if (services.Instances.Instances.Contains(temp))
                throw new InvalidOperationException("Сборка осталась в списке.");
            if (Directory.Exists(folder))
                throw new InvalidOperationException("Папка сборки не удалена.");
            temp = null;
            return "временная сборка удалена";
        });

        if (args.Contains("--optifine", StringComparer.OrdinalIgnoreCase))
        {
            await Check("optifine-install", async () =>
            {
                var support = await services.Meta.GetOptiFineSupportAsync("1.12.2");
                var best = support.Best ?? throw new InvalidOperationException("OptiFine недоступен для 1.12.2.");
                var instance = new GameInstance
                {
                    Name = "NekoCraft OptiFineTest",
                    MinecraftVersion = "1.12.2",
                    Loader = LoaderKind.OptiFine,
                    LoaderVersion = best.Spec,
                    IconStyle = 4,
                    Note = "Временная сборка для проверки установки OptiFine."
                };
                await services.Instances.AddAsync(instance);
                try
                {
                    var profileId = await services.Launch.EnsureOptiFineInstalledAsync(instance);
                    var profileFile = Path.Combine(services.Paths.VersionsRoot, profileId, profileId + ".json");
                    if (!File.Exists(profileFile))
                        throw new InvalidOperationException("Профиль OptiFine не создан: " + profileFile);
                    var libraries = Path.Combine(services.Paths.LibrariesRoot, "optifine");
                    if (!Directory.Exists(libraries))
                        throw new InvalidOperationException("Библиотеки OptiFine не скопированы в meta\\libraries.");
                    return $"{instance.LoaderText} → {profileId} · библиотеки на месте";
                }
                finally
                {
                    await services.Instances.DeleteAsync(instance);
                }
            });
        }

        if (args.Contains("--optifine-launch", StringComparer.OrdinalIgnoreCase))
        {
            await Check("optifine-launch", async () =>
            {
                var support = await services.Meta.GetOptiFineSupportAsync("1.20.1");
                var best = support.Best ?? throw new InvalidOperationException("OptiFine недоступен для 1.20.1.");
                var instance = new GameInstance
                {
                    Name = "NekoCraft OptiFineLaunchTest",
                    MinecraftVersion = "1.20.1",
                    Loader = LoaderKind.OptiFine,
                    LoaderVersion = best.Spec,
                    IconStyle = 2,
                    Note = "Временная сборка для проверки запуска OptiFine."
                };
                await services.Instances.AddAsync(instance);
                Process? process = null;
                var started = DateTime.UtcNow;
                try
                {
                    process = await services.Launch.LaunchAsync(instance);
                    var deadline = DateTime.UtcNow.AddSeconds(180);
                    while (DateTime.UtcNow < deadline)
                    {
                        if (process.HasExited)
                        {
                            var logPath = Path.Combine(instance.LogsDirectory, "latest.log");
                            var tail = File.Exists(logPath)
                                ? string.Join(" ", File.ReadLines(logPath).TakeLast(8))
                                : "лог недоступен";
                            throw new InvalidOperationException(
                                $"OptiFine завершился с кодом {process.ExitCode}: {Fmt.WithoutCodes(tail)}");
                        }
                        process.Refresh();
                        if (process.MainWindowHandle != IntPtr.Zero) break;
                        await Task.Delay(500);
                    }
                    if (process.MainWindowHandle == IntPtr.Zero)
                        throw new InvalidOperationException("OptiFine не открыл окно за 180 секунд.");
                    var consoleLines = services.Console.Snapshot(instance.Id);
                    if (consoleLines.Count < 3)
                        throw new InvalidOperationException($"Консоль получила только {consoleLines.Count} строк.");
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync();
                    for (var i = 0; i < 20 && services.Launch.IsRunning(instance); i++)
                        await Task.Delay(100);
                    return $"OptiFine открыл окно за {(DateTime.UtcNow - started).TotalSeconds:0} с · консоль {consoleLines.Count} строк";
                }
                finally
                {
                    if (process is { HasExited: false })
                    {
                        try { process.Kill(entireProcessTree: true); } catch { /* ignored */ }
                        try { await process.WaitForExitAsync(); } catch { /* ignored */ }
                    }
                    for (var i = 0; i < 20 && services.Launch.IsRunning(instance); i++)
                        await Task.Delay(100);
                    await services.Instances.DeleteAsync(instance);
                }
            });
        }

        if (args.Contains("--forge-optifine", StringComparer.OrdinalIgnoreCase))
        {
            await Check("forge-optifine", async () =>
            {
                var support = await services.Meta.GetOptiFineSupportAsync("1.20.1");
                var best = support.Best ?? throw new InvalidOperationException("OptiFine недоступен для 1.20.1.");
                var forge = await services.Meta.GetForgePromotionsForAsync("1.20.1");
                if (forge is null) throw new InvalidOperationException("Forge недоступен для 1.20.1.");
                var instance = new GameInstance
                {
                    Name = "NekoCraft ForgeOptiFineTest",
                    MinecraftVersion = "1.20.1",
                    Loader = LoaderKind.ForgeOptiFine,
                    LoaderVersion = forge.Recommended ?? forge.Latest,
                    OptiFineVersion = best.Spec,
                    IconStyle = 3,
                    Note = "Временная сборка для проверки Forge + OptiFine."
                };
                await services.Instances.AddAsync(instance);
                try
                {
                    var modPath = await services.Launch.EnsureForgeOptiFinePreparedAsync(instance);
                    var jar = System.IO.Compression.ZipFile.OpenRead(modPath);
                    try
                    {
                        if (jar.GetEntry("META-INF/mods.toml") is null
                            || jar.GetEntry("META-INF/services/cpw.mods.modlauncher.api.ITransformationService") is null)
                            throw new InvalidOperationException("В mods попал не OptiFine-мод: " + modPath);
                    }
                    finally { jar.Dispose(); }
                    return $"{instance.LoaderText} · {Path.GetFileName(modPath)} · mods.toml и ITransformationService внутри";
                }
                finally
                {
                    await services.Instances.DeleteAsync(instance);
                }
            });
        }

        if (args.Contains("--forge-optifine-launch", StringComparer.OrdinalIgnoreCase))
        {
            await Check("forge-optifine-launch", async () =>
            {
                var support = await services.Meta.GetOptiFineSupportAsync("1.20.1");
                var best = support.Best ?? throw new InvalidOperationException("OptiFine недоступен для 1.20.1.");
                var forge = await services.Meta.GetForgePromotionsForAsync("1.20.1");
                if (forge is null) throw new InvalidOperationException("Forge недоступен для 1.20.1.");
                var instance = new GameInstance
                {
                    Name = "NekoCraft ForgeOptiFineLaunchTest",
                    MinecraftVersion = "1.20.1",
                    Loader = LoaderKind.ForgeOptiFine,
                    LoaderVersion = forge.Recommended ?? forge.Latest,
                    OptiFineVersion = best.Spec,
                    IconStyle = 3,
                    Note = "Временная сборка для проверки запуска Forge + OptiFine."
                };
                await services.Instances.AddAsync(instance);
                Process? process = null;
                var started = DateTime.UtcNow;
                try
                {
                    process = await services.Launch.LaunchAsync(instance);
                    var deadline = DateTime.UtcNow.AddSeconds(240);
                    while (DateTime.UtcNow < deadline)
                    {
                        if (process.HasExited)
                        {
                            var logPath = Path.Combine(instance.LogsDirectory, "latest.log");
                            var tail = File.Exists(logPath)
                                ? string.Join(" ", File.ReadLines(logPath).TakeLast(8))
                                : "лог недоступен";
                            throw new InvalidOperationException(
                                $"Forge + OptiFine завершился с кодом {process.ExitCode}: {Fmt.WithoutCodes(tail)}");
                        }
                        process.Refresh();
                        if (process.MainWindowHandle != IntPtr.Zero) break;
                        await Task.Delay(500);
                    }
                    if (process.MainWindowHandle == IntPtr.Zero)
                        throw new InvalidOperationException("Forge + OptiFine не открыл окно за 240 секунд.");
                    var logFile = Path.Combine(instance.LogsDirectory, "latest.log");
                    var optifineSeen = false;
                    var logDeadline = DateTime.UtcNow.AddSeconds(20);
                    while (DateTime.UtcNow < logDeadline && !optifineSeen)
                    {
                        if (File.Exists(logFile))
                        {
                            try
                            {
                                using var reader = new FileStream(logFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                                using var stream = new StreamReader(reader);
                                var text = await stream.ReadToEndAsync();
                                optifineSeen = text.Contains("OptiFine", StringComparison.OrdinalIgnoreCase);
                            }
                            catch { /* файл ещё пишется */ }
                        }
                        if (!optifineSeen) await Task.Delay(500);
                    }
                    if (!optifineSeen)
                        throw new InvalidOperationException("Игра открыла окно, но OptiFine не упомянут в latest.log.");
                    var consoleLines = services.Console.Snapshot(instance.Id);
                    if (consoleLines.Count < 3)
                        throw new InvalidOperationException($"Консоль получила только {consoleLines.Count} строк.");
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync();
                    for (var i = 0; i < 20 && services.Launch.IsRunning(instance); i++)
                        await Task.Delay(100);
                    return $"Forge + OptiFine открыл окно за {(DateTime.UtcNow - started).TotalSeconds:0} с · OptiFine в логе · консоль {consoleLines.Count} строк";
                }
                finally
                {
                    if (process is { HasExited: false })
                    {
                        try { process.Kill(entireProcessTree: true); } catch { /* ignored */ }
                        try { await process.WaitForExitAsync(); } catch { /* ignored */ }
                    }
                    for (var i = 0; i < 20 && services.Launch.IsRunning(instance); i++)
                        await Task.Delay(100);
                    await services.Instances.DeleteAsync(instance);
                }
            });
        }

        if (args.Contains("--neoforge", StringComparer.OrdinalIgnoreCase))
        {
            await Check("neoforge-install", async () =>
            {
                var support = await services.Meta.GetNeoForgeSupportAsync("1.21.1");
                var version = support.Version ?? throw new InvalidOperationException("NeoForge недоступен для 1.21.1.");
                var instance = new GameInstance
                {
                    Name = "NekoCraft NeoForgeTest",
                    MinecraftVersion = "1.21.1",
                    Loader = LoaderKind.NeoForge,
                    LoaderVersion = version,
                    IconStyle = 1,
                    Note = "Временная сборка для проверки установки NeoForge."
                };
                await services.Instances.AddAsync(instance);
                try
                {
                    var profileId = await services.Launch.EnsureNeoForgeInstalledAsync(instance);
                    var profileFile = Path.Combine(services.Paths.VersionsRoot, profileId, profileId + ".json");
                    if (!File.Exists(profileFile))
                        throw new InvalidOperationException("Профиль NeoForge не создан: " + profileFile);
                    return $"1.21.1 · NeoForge {version} → {profileId}";
                }
                finally
                {
                    await services.Instances.DeleteAsync(instance);
                }
            });

            await Check("neoforge-legacy-install", async () =>
            {
                var support = await services.Meta.GetNeoForgeSupportAsync("1.20.1");
                if (!support.IsSupported || !support.IsLegacy)
                    throw new InvalidOperationException("NeoForge для 1.20.1 должен быть доступен как legacy-форк.");
                var version = support.Version ?? throw new InvalidOperationException("NeoForge недоступен для 1.20.1.");
                var instance = new GameInstance
                {
                    Name = "NekoCraft NeoForgeLegacyTest",
                    MinecraftVersion = "1.20.1",
                    Loader = LoaderKind.NeoForge,
                    LoaderVersion = version,
                    IconStyle = 2,
                    Note = "Временная сборка для проверки legacy-установки NeoForge."
                };
                await services.Instances.AddAsync(instance);
                try
                {
                    var profileId = await services.Launch.EnsureNeoForgeInstalledAsync(instance);
                    var profileFile = Path.Combine(services.Paths.VersionsRoot, profileId, profileId + ".json");
                    if (!File.Exists(profileFile))
                        throw new InvalidOperationException("Профиль NeoForge не создан: " + profileFile);
                    var node = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(profileFile)) as System.Text.Json.Nodes.JsonObject;
                    var inherits = node?["inheritsFrom"]?.GetValue<string>();
                    if (!string.Equals(inherits, "1.20.1", StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Legacy-профиль NeoForge не наследует 1.20.1.");
                    var found = await services.Meta.FindInstalledNeoForgeAsync(instance);
                    if (found is null || !string.Equals(found.Id, profileId, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("FindInstalledNeoForgeAsync не нашёл legacy-профиль " + profileId);
                    return $"1.20.1 · NeoForge {version} → {profileId} (наследует 1.20.1)";
                }
                finally
                {
                    await services.Instances.DeleteAsync(instance);
                }
            });
        }

        if (args.Contains("--neoforge-launch", StringComparer.OrdinalIgnoreCase))
        {
            await Check("neoforge-launch", async () =>
            {
                var support = await services.Meta.GetNeoForgeSupportAsync("1.21.1");
                var version = support.Version ?? throw new InvalidOperationException("NeoForge недоступен для 1.21.1.");
                var instance = new GameInstance
                {
                    Name = "NekoCraft NeoForgeLaunchTest",
                    MinecraftVersion = "1.21.1",
                    Loader = LoaderKind.NeoForge,
                    LoaderVersion = version,
                    IconStyle = 1,
                    Note = "Временная сборка для проверки запуска NeoForge."
                };
                await services.Instances.AddAsync(instance);
                Process? process = null;
                var started = DateTime.UtcNow;
                try
                {
                    process = await services.Launch.LaunchAsync(instance);
                    var deadline = DateTime.UtcNow.AddSeconds(240);
                    while (DateTime.UtcNow < deadline)
                    {
                        if (process.HasExited)
                        {
                            var logPath = Path.Combine(instance.LogsDirectory, "latest.log");
                            var tail = File.Exists(logPath)
                                ? string.Join(" ", File.ReadLines(logPath).TakeLast(8))
                                : "лог недоступен";
                            throw new InvalidOperationException(
                                $"NeoForge завершился с кодом {process.ExitCode}: {Fmt.WithoutCodes(tail)}");
                        }
                        process.Refresh();
                        if (process.MainWindowHandle != IntPtr.Zero) break;
                        await Task.Delay(500);
                    }
                    if (process.MainWindowHandle == IntPtr.Zero)
                        throw new InvalidOperationException("NeoForge не открыл окно за 240 секунд.");
                    var consoleLines = services.Console.Snapshot(instance.Id);
                    if (consoleLines.Count < 3)
                        throw new InvalidOperationException($"Консоль получила только {consoleLines.Count} строк.");
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync();
                    for (var i = 0; i < 20 && services.Launch.IsRunning(instance); i++)
                        await Task.Delay(100);
                    return $"NeoForge {version} открыл окно за {(DateTime.UtcNow - started).TotalSeconds:0} с · консоль {consoleLines.Count} строк";
                }
                finally
                {
                    if (process is { HasExited: false })
                    {
                        try { process.Kill(entireProcessTree: true); } catch { /* ignored */ }
                        try { await process.WaitForExitAsync(); } catch { /* ignored */ }
                    }
                    for (var i = 0; i < 20 && services.Launch.IsRunning(instance); i++)
                        await Task.Delay(100);
                    await services.Instances.DeleteAsync(instance);
                }
            });
        }

        if (args.Contains("--launch", StringComparer.OrdinalIgnoreCase))
        {
            await Check("launch-smoke", async () =>
            {
                var instance = new GameInstance
                {
                    Name = "NekoCraft LaunchTest",
                    MinecraftVersion = "1.21.4",
                    Loader = LoaderKind.Vanilla,
                    LoaderVersion = null,
                    IconStyle = 1,
                    Note = "Временная сборка для проверки запуска игры."
                };
                await services.Instances.AddAsync(instance);
                var started = DateTime.UtcNow;
                Process? process = null;
                try
                {
                    process = await services.Launch.LaunchAsync(instance);
                    var deadline = DateTime.UtcNow.AddSeconds(120);
                    while (DateTime.UtcNow < deadline)
                    {
                        if (process.HasExited)
                        {
                            var log = Path.Combine(instance.LogsDirectory, "latest.log");
                            var tail = File.Exists(log)
                                ? string.Join(" ", File.ReadLines(log).TakeLast(8))
                                : "лог недоступен";
                            throw new InvalidOperationException(
                                $"Minecraft завершился с кодом {process.ExitCode}: {Fmt.WithoutCodes(tail)}");
                        }
                        process.Refresh();
                        if (process.MainWindowHandle != IntPtr.Zero) break;
                        await Task.Delay(500);
                    }
                    if (process.MainWindowHandle == IntPtr.Zero)
                        throw new InvalidOperationException("Minecraft не открыл окно за 120 секунд.");
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync();
                    for (var i = 0; i < 20 && services.Launch.IsRunning(instance); i++)
                        await Task.Delay(100);
                    return $"Minecraft открыл окно за {(DateTime.UtcNow - started).TotalSeconds:0} с и был закрыт тестом";
                }
                finally
                {
                    if (process is { HasExited: false })
                    {
                        try { process.Kill(entireProcessTree: true); } catch { /* ignored */ }
                        try { await process.WaitForExitAsync(); } catch { /* ignored */ }
                    }
                    for (var i = 0; i < 20 && services.Launch.IsRunning(instance); i++)
                        await Task.Delay(100);
                    await services.Instances.DeleteAsync(instance);
                }
            });
        }

        if (previousSelection is not null && services.Instances.Instances.Contains(previousSelection))
        {
            services.Instances.Selected = previousSelection;
            try { await services.Instances.SaveAsync(); } catch { /* ignored */ }
        }

        log.Add(failed == 0 ? "RESULT: OK" : $"RESULT: FAILED ({failed})");

        var output = ResolveLogPath(services, args);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            await File.WriteAllLinesAsync(output, log);
        }
        catch { /* ignored */ }

        return failed == 0 ? 0 : 1;
    }

    private static string ResolveLogPath(AppServices services, string[] args)
    {
        var index = Array.FindIndex(args, a => string.Equals(a, "--selftest", StringComparison.OrdinalIgnoreCase));
        if (index >= 0 && index + 1 < args.Length && !args[index + 1].StartsWith("--", StringComparison.Ordinal))
            return Path.GetFullPath(args[index + 1]);
        return Path.Combine(services.Paths.LogsRoot, "selftest.log");
    }
}
