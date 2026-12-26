using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NekoCraft.Launcher.Dialogs;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

/// <summary>Режим разработчика: --shots &lt;dir&gt; сохраняет PNG-кадры страниц лаунчера.</summary>
public static class ScreenshotRunner
{
    private static readonly (string Key, string File, int WaitMs)[] Pages =
    {
        ("home", "01-home.png", 3800),
        ("instances", "02-instances.png", 2200),
        ("profile", "02b-profile.png", 1600),
        ("accounts", "02c-accounts.png", 1800),
        ("skins", "02d-skins.png", 2600),
        ("mods", "03-mods.png", 4500),
        ("packs", "04-packs.png", 4500),
        ("shaders", "04b-shaders.png", 5000),
        ("modpacks", "04c-modpacks.png", 5000),
        ("servers", "05-servers.png", 5200),
        ("about", "06-about.png", 2600),
        ("settings", "07-settings.png", 6200),
        ("console", "13-console.png", 700)
    };

    public static async Task RunAsync(MainWindow window, string[] args)
    {
        var directory = ResolveDirectory(args);
        Directory.CreateDirectory(directory);
        var log = new List<string>();

        try
        {
            if (!window.IsLoaded)
            {
                var loaded = new TaskCompletionSource();
                void Handler(object? _, RoutedEventArgs __)
                {
                    window.Loaded -= Handler;
                    loaded.TrySetResult();
                }
                window.Loaded += Handler;
                await loaded.Task;
            }

            window.WindowState = WindowState.Normal;
            window.Width = 1400;
            window.Height = 880;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = 24;
            window.Top = 24;
            // Окно стенда не должно ловить случайные клики мыши, пока идут замеры и съёмка.
            window.IsHitTestVisible = false;
            window.UpdateLayout();
            await PumpAsync(window.Dispatcher, 900);
            SeedConsoleDemo(window.Services);

            foreach (var page in Pages)
            {
                window.NavigateTo(page.Key);
                window.UpdateLayout();
                log.Add($"{DateTime.Now:HH:mm:ss}  nav {page.Key,-10} -> {window.CurrentPageKey}");
                await PumpAsync(window.Dispatcher, page.WaitMs);
                window.UpdateLayout();
                var viewer = window.PageScrollViewer;
                log.Add($"{DateTime.Now:HH:mm:ss}  pre {page.Key,-10} -> {window.CurrentPageKey}  offset {viewer?.VerticalOffset:0}/{viewer?.ScrollableHeight:0}");
                viewer?.ScrollToTop();
                window.UpdateLayout();

                var path = Path.Combine(directory, page.File);
                Capture(window, path);
                log.Add($"{DateTime.Now:HH:mm:ss}  {page.Key,-10}  {path}");
                await CaptureScrolledAsync(window, directory, page.File, log);
            }

            log.Add($"{DateTime.Now:HH:mm:ss}  готово: {Pages.Length} кадров");
            await CaptureDialogsAsync(window, directory, log);
        }
        catch (Exception ex)
        {
            log.Add("ERROR: " + ex);
            try { App.WriteCrash(ex); } catch { /* ignored */ }
        }
        finally
        {
            try { await File.WriteAllLinesAsync(Path.Combine(directory, "screenshots.log"), log); }
            catch { /* ignored */ }
            Application.Current?.Shutdown();
        }
    }

    private static void SeedConsoleDemo(AppServices services)
    {
        var instance = services.Instances.Selected ?? services.Instances.Instances.FirstOrDefault();
        if (instance is null) return;
        var console = services.Console;
        var loader = instance.Loader == LoaderKind.Vanilla ? "Vanilla" : instance.LoaderText;
        var java = instance.MinecraftVersion is "1.12.2" or "1.8.9" ? "Java 8" : "Java 21";
        var mods = instance.SupportsMods
            ? new[] { "fabric-api 0.92.2+1.20.1", "sodium 0.5.11+mc1.20.1", "iris 1.7.6+1.20.1" }
            : Array.Empty<string>();

        var start = DateTime.Now.AddSeconds(-11);
        void Log(int offset, string text)
            => console.Append(instance, $"[{start.AddSeconds(offset):HH:mm:ss}] {text}");

        console.AppendSystem(instance, $"NekoCraft · {instance.FullVersionText} · {java}", start.AddSeconds(-1));
        Log(0, $"[main/INFO]: Loading Minecraft {instance.MinecraftVersion} with {loader}");
        if (mods.Length > 0)
        {
            Log(1, $"[main/INFO]: Loading {mods.Length} mods:");
            foreach (var mod in mods) Log(1, "  - " + mod);
        }
        else
        {
            Log(1, "[main/INFO]: No mods detected, starting vanilla");
        }
        Log(3, "[Render thread/INFO]: Backend library: LWJGL version 3.3.2+13");
        Log(4, "[Render thread/INFO]: OpenGL info: NVIDIA GeForce RTX 3060/PCIe/SSE2, 4.6.0");
        Log(4, "[Render thread/WARN]: Resource pack 'Старый текстурпак' targets an older format, converting.");
        Log(5, "[Worker-Main-2/INFO]: Loaded 1269 recipes and 74 advancements");
        Log(7, "[Render thread/ERROR]: Пример ошибки: не найдена текстура из ресурспака — игра продолжает работу.");
        Log(8, "[Render thread/INFO]: Sound engine started");
        console.AppendSystem(instance, "Игра закрыта · код выхода 0 · вывод сохранён в logs\\latest.log", start.AddSeconds(10));
    }

    private static async Task CaptureScrolledAsync(MainWindow window, string directory, string file, List<string> log)
    {
        var scroll = window.PageScrollViewer;
        if (scroll is null || scroll.ScrollableHeight < 8) return;

        var stem = Path.GetFileNameWithoutExtension(file);
        var index = 2;
        while (index <= 4)
        {
            var next = Math.Min(scroll.VerticalOffset + scroll.ViewportHeight * 0.82, scroll.ScrollableHeight);
            if (next - scroll.VerticalOffset < 40) break;
            scroll.ScrollToVerticalOffset(next);
            window.UpdateLayout();
            await PumpAsync(window.Dispatcher, 650);
            window.UpdateLayout();

            var extra = Path.Combine(directory, $"{stem}-{index}.png");
            Capture(window, extra);
            log.Add($"{DateTime.Now:HH:mm:ss}  {stem}-{index}  {extra}");
            index++;
            if (next >= scroll.ScrollableHeight - 1) break;
        }

        scroll.ScrollToTop();
        await PumpAsync(window.Dispatcher, 200);
    }

    private static async Task CaptureDialogsAsync(MainWindow window, string directory, List<string> log)
    {
        var services = window.Services;
        var instance = services.Instances.Selected ?? services.Instances.Instances.FirstOrDefault();
        window.NavigateTo("home");
        window.UpdateLayout();
        await PumpAsync(window.Dispatcher, 350);

        await ShotDialogAsync(window, services, new CreateInstanceDialog(services), 650,
            "08-dialog-create.png", 4500, directory, log);
        await ShotDialogAsync(window, services, new CreateInstanceDialog(services), 650,
            "08-dialog-create-1.12.2.png", 2500, directory, log,
            dialog => ((CreateInstanceDialog)dialog).PreviewVersion("1.12.2"), 9000);
        await ShotDialogAsync(window, services, new CreateInstanceDialog(services), 650,
            "08b-dialog-create-1.20.1.png", 2500, directory, log,
            dialog => ((CreateInstanceDialog)dialog).PreviewVersion("1.20.1"), 10000);
        await ShotDialogAsync(window, services, new AddServerDialog(services), 520,
            "09-dialog-server.png", 2600, directory, log);
        if (instance is not null)
        {
            await ShotDialogAsync(window, services, new InstanceSettingsDialog(services, instance), 690,
                "10-dialog-instance.png", 1200, directory, log);
        }
        await ShotDialogAsync(window, services,
            new ConfirmDialog("Удалить сборку?", "Сборка «Креатив» и все её моды будут удалены. Это действие нельзя отменить.", "Удалить"),
            470, "11-dialog-confirm.png", 800, directory, log);

        var project = new ModrinthProject
        {
            ProjectId = "AANobbMI",
            Slug = "sodium",
            Title = "Sodium",
            Description = "Современный движок рендеринга для Minecraft: выше FPS, меньше фризов и красивая графика без потери производительности.",
            Author = "jellysquid3",
            IconUrl = "https://cdn.modrinth.com/data/AANobbMI/295862f4724dc3f78df3447ad6072b2dcd3ef0c9.png",
            Downloads = 31_800_000,
            Categories = new List<string> { "optimization", "fabric" },
            Versions = new List<string> { "1.21.4" }
        };
        await ShotDialogAsync(window, services, new InstallDialog(services, project, CatalogKind.Mod), 590,
            "12-dialog-install.png", 3200, directory, log,
            dialog => ((InstallDialog)dialog).PreviewTarget("Креатив"), 3200);

        // 12b: реальный файл-дубль во временной сборке — проверяем предупреждение «уже установлено».
        GameInstance? duplicateInstance = null;
        var previousSelection = services.Instances.Selected;
        try
        {
            var loader = await services.Meta.GetFabricLoaderVersionAsync("1.21.4");
            duplicateInstance = new GameInstance
            {
                Name = "Дубль-тест",
                MinecraftVersion = "1.21.4",
                Loader = LoaderKind.Fabric,
                LoaderVersion = loader,
                IconStyle = 1,
                Note = "Временная сборка для скриншота предупреждения о дубле."
            };
            await services.Instances.AddAsync(duplicateInstance);
            var bestFile = await services.Modrinth.GetBestFileAsync(project.ProjectId, duplicateInstance, CatalogKind.Mod);
            var existingPath = ModrinthService.InstallPath(duplicateInstance, CatalogKind.Mod, bestFile.FileName);
            Directory.CreateDirectory(Path.GetDirectoryName(existingPath)!);
            await File.WriteAllBytesAsync(existingPath, new byte[Math.Max(1, (int)Math.Min(bestFile.Size, 4096))]);
            await ShotDialogAsync(window, services, new InstallDialog(services, project, CatalogKind.Mod), 590,
                "12b-dialog-install-duplicate.png", 2600, directory, log,
                dialog => ((InstallDialog)dialog).PreviewTarget(duplicateInstance.Name), 3200);
        }
        catch (Exception ex)
        {
            log.Add($"{DateTime.Now:HH:mm:ss}  duplicate shot skipped: {Fmt.WithoutCodes(ex.Message)}");
        }
        finally
        {
            if (duplicateInstance is not null)
            {
                try { await services.Instances.DeleteAsync(duplicateInstance); } catch { /* ignored */ }
            }
            if (previousSelection is not null && services.Instances.Instances.Contains(previousSelection))
            {
                services.Instances.Selected = previousSelection;
                try { await services.Instances.SaveAsync(); } catch { /* ignored */ }
            }
        }
    }

    private static async Task ShotDialogAsync(MainWindow window, AppServices services, UserControl dialog,
        double width, string file, int waitMs, string directory, List<string> log,
        Action<UserControl>? prepare = null, int prepareWaitMs = 0)
    {
        services.Ui.ShowDialog(dialog, width);
        await PumpAsync(window.Dispatcher, waitMs);
        if (prepare is not null)
        {
            prepare(dialog);
            await PumpAsync(window.Dispatcher, prepareWaitMs);
        }
        window.UpdateLayout();

        var path = Path.Combine(directory, file);
        Capture(window, path);
        log.Add($"{DateTime.Now:HH:mm:ss}  dialog {Path.GetFileNameWithoutExtension(file),-18}  {path}");

        services.Ui.CloseDialog();
        await PumpAsync(window.Dispatcher, 300);
    }

    private static string ResolveDirectory(string[] args)
    {
        var index = Array.FindIndex(args, a => a.Equals("--shots", StringComparison.OrdinalIgnoreCase));
        var value = index >= 0 && index + 1 < args.Length
            ? args[index + 1]
            : Path.Combine(Path.GetTempPath(), "NekoCraftShots");
        return Path.GetFullPath(value);
    }

    private static async Task PumpAsync(Dispatcher dispatcher, int milliseconds)
    {
        await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
        await Task.Delay(milliseconds);
        await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ContextIdle);
    }

    private static void Capture(MainWindow window, string path)
    {
        var width = (int)Math.Ceiling(window.ActualWidth);
        var height = (int)Math.Ceiling(window.ActualHeight);
        if (width <= 0 || height <= 0)
            throw new InvalidOperationException("Окно ещё не получило размер для скриншота.");

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(window);

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
