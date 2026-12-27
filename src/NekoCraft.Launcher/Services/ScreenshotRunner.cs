using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NekoCraft.Launcher.Controls;
using NekoCraft.Launcher.Dialogs;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Views;

namespace NekoCraft.Launcher.Services;

/// <summary>Режим разработчика: --shots &lt;dir&gt; сохраняет PNG-кадры страниц лаунчера.</summary>
public static class ScreenshotRunner
{
    private static readonly (string Key, string File, int WaitMs)[] Pages =
    {
        ("home", "01-home.png", 3800),
        ("catalog", "02-catalog.png", 5200),
        ("instances", "03-instances.png", 2200),
        ("accounts", "04-accounts.png", 1800),
        ("skins", "05-skins.png", 2600),
        ("servers", "06-servers.png", 5200),
        ("settings", "07-settings.png", 3200),
        ("console", "08-console.png", 700)
    };

    public static async Task RunAsync(MainWindow window, string[] args)
    {
        var directory = ResolveDirectory(window.Services, args);
        Directory.CreateDirectory(directory);
        var log = new List<string>();

        try
        {
            window.WindowState = WindowState.Normal;
            window.Width = 1400;
            window.Height = 880;
            window.Position = new PixelPoint(24, 24);
            // Окно стенда не должно ловить случайные клики мыши, пока идут замеры и съёмка.
            window.IsHitTestVisible = false;
            await PumpAsync(Dispatcher.UIThread, 900);
            SeedConsoleDemo(window.Services);

            foreach (var page in Pages)
            {
                window.NavTo(page.Key);
                log.Add($"{DateTime.Now:HH:mm:ss}  nav {page.Key,-10} -> {window.CurrentKey}");
                await PumpAsync(Dispatcher.UIThread, page.WaitMs);
                if (window.CurrentKey != page.Key)
                {
                    log.Add($"{DateTime.Now:HH:mm:ss}  skip {page.Key} (перешли на {window.CurrentKey})");
                    continue;
                }

                var path = Path.Combine(directory, page.File);
                CaptureWindow(window, path);
                log.Add($"{DateTime.Now:HH:mm:ss}  {page.Key,-10}  {path}");
                await CaptureScrolledAsync(window, directory, page.File, log);
            }

            log.Add($"{DateTime.Now:HH:mm:ss}  готово: {Pages.Length} кадров");
            await CaptureDialogsAsync(window, directory, log);
        }
        catch (Exception ex)
        {
            log.Add("ERROR: " + ex);
            App.WriteCrash(ex);
        }
        finally
        {
            try { await File.WriteAllLinesAsync(Path.Combine(directory, "screenshots.log"), log); }
            catch { /* ignored */ }
            Dispatcher.UIThread.Post(() => Environment.Exit(0));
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

    private static ScrollViewer? FindPageScroll(Control? page)
    {
        if (page is null) return null;
        if (page is ScrollViewer self) return self;
        return page.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault(s => s.IsVisible);
    }

    private static async Task CaptureScrolledAsync(MainWindow window, string directory, string file, List<string> log)
    {
        var scroll = FindPageScroll(window.CurrentPageControl);
        if (scroll is null) return;
        var max = Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height);
        if (max < 12) return;

        var stem = Path.GetFileNameWithoutExtension(file);
        var index = 2;
        var y = 0.0;
        while (index <= 4)
        {
            var next = Math.Min(y + scroll.Viewport.Height * 0.82, max);
            if (next - y < 40) break;
            scroll.Offset = new Vector(0, next);
            y = next;
            await PumpAsync(Dispatcher.UIThread, 650);
            window.UpdateLayout();

            var extra = Path.Combine(directory, $"{stem}-{index}.png");
            CaptureWindow(window, extra);
            log.Add($"{DateTime.Now:HH:mm:ss}  {stem}-{index}  {extra}");
            index++;
            if (y >= max - 1) break;
        }

        scroll.Offset = new Vector(0, 0);
        await PumpAsync(Dispatcher.UIThread, 200);
    }

    private static async Task CaptureDialogsAsync(MainWindow window, string directory, List<string> log)
    {
        var services = window.Services;
        var instance = services.Instances.Selected ?? services.Instances.Instances.FirstOrDefault();
        window.NavTo("home");
        await PumpAsync(Dispatcher.UIThread, 400);

        try
        {
            var confirm = new ConfirmDialog { Title = "Удалить сборку?" };
            confirm.TitleText.Text = "Удалить сборку?";
            confirm.MessageText.Text = "Сборка «Креатив» и все её моды будут удалены. Это действие нельзя отменить.";
            confirm.ConfirmButton.Content = "Удалить";
            confirm.ConfirmButton.Classes.Remove("primary");
            confirm.ConfirmButton.Classes.Add("danger");
            await CaptureDialogAsync(window, confirm, "09-dialog-confirm.png", 800, directory, log);
        }
        catch (Exception ex) { log.Add("confirm dialog skipped: " + Fmt.WithoutCodes(ex.Message)); }

        try
        {
            var create = new CreateInstanceDialog(services);
            await CaptureDialogAsync(window, create, "10-dialog-create.png", 4500, directory, log);
        }
        catch (Exception ex) { log.Add("create dialog skipped: " + Fmt.WithoutCodes(ex.Message)); }

        if (instance is not null)
        {
            try
            {
                var settings = new InstanceSettingsDialog(services, instance);
                await CaptureDialogAsync(window, settings, "11-dialog-instance.png", 1200, directory, log);
            }
            catch (Exception ex) { log.Add("instance dialog skipped: " + Fmt.WithoutCodes(ex.Message)); }
        }

        try
        {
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
            var install = new InstallDialog(services, project, CatalogKind.Mod, CatalogSource.Modrinth);
            await CaptureDialogAsync(window, install, "12-dialog-install.png", 3400, directory, log);
        }
        catch (Exception ex) { log.Add("install dialog skipped: " + Fmt.WithoutCodes(ex.Message)); }

        try
        {
            var input = new InputDialog(new InputDialogOptions(
                "Новый офлайн-аккаунт",
                "Локальный профиль без входа. Ник и UUID попадут в Minecraft при запуске.",
                Placeholder: "Например, NekoSteve",
                Hint: "3–16 символов: латиница, цифры и подчёркивание. Ник можно изменить позже.",
                OkText: "Создать",
                MaxLength: 16));
            await CaptureDialogAsync(window, input, "13-dialog-input.png", 700, directory, log);
        }
        catch (Exception ex) { log.Add("input dialog skipped: " + Fmt.WithoutCodes(ex.Message)); }

        try
        {
            var code = new MicrosoftDeviceCode("DEVICECODE", "K7Q9-P2XM", "https://www.microsoft.com/link",
                "https://www.microsoft.com/link", 900, 5, "Введите код на странице входа Microsoft.");
            var ms = new DeviceCodeDialog(services, code);
            ms.EnablePreview();
            await CaptureDialogAsync(window, ms, "14-dialog-microsoft.png", 800, directory, log);
        }
        catch (Exception ex) { log.Add("microsoft dialog skipped: " + Fmt.WithoutCodes(ex.Message)); }

        try
        {
            var code = new MicrosoftDeviceCode("DEVICECODE", "K7Q9-P2XM", "https://www.microsoft.com/link",
                "https://www.microsoft.com/link", 900, 5, "Введите код на странице входа Microsoft.");
            var ms = new DeviceCodeDialog(services, code);
            ms.EnablePreview();
            ms.Show(window);
            await PumpAsync(Dispatcher.UIThread, 400);
            var account = new Account
            {
                Kind = AccountKind.Microsoft,
                Name = "NekoSteve",
                Uuid = "8b9c7f5e-2d4a-4e6f-9a1b-3c5d7e9f1a2b",
                AccessToken = "preview"
            };
            await ms.PreviewSuccessAsync(account);
            await PumpAsync(Dispatcher.UIThread, 700);
            var path = Path.Combine(directory, "15-dialog-microsoft-success.png");
            CaptureWindow(ms, path);
            log.Add($"{DateTime.Now:HH:mm:ss}  dialog {"15-dialog-microsoft-success.png",-18}  {path}");
            ms.Close();
            await PumpAsync(Dispatcher.UIThread, 250);
        }
        catch (Exception ex) { log.Add("microsoft success dialog skipped: " + Fmt.WithoutCodes(ex.Message)); }
    }

    private static async Task CaptureDialogAsync(MainWindow owner, Window dialog, string file, int waitMs, string directory, List<string> log)
    {
        dialog.Show(owner);
        await PumpAsync(Dispatcher.UIThread, waitMs);
        var path = Path.Combine(directory, file);
        CaptureWindow(dialog, path);
        log.Add($"{DateTime.Now:HH:mm:ss}  dialog {Path.GetFileNameWithoutExtension(file),-18}  {path}");
        dialog.Close();
        await PumpAsync(Dispatcher.UIThread, 250);
    }

    private static string ResolveDirectory(AppServices services, string[] args)
    {
        var index = Array.FindIndex(args, a => a.Equals("--shots", StringComparison.OrdinalIgnoreCase));
        var value = index >= 0 && index + 1 < args.Length && !args[index + 1].StartsWith("--", StringComparison.Ordinal)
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

    private static void CaptureWindow(Window window, string path)
    {
        var width = (int)Math.Ceiling(window.Bounds.Width);
        var height = (int)Math.Ceiling(window.Bounds.Height);
        if (width <= 0 || height <= 0)
            throw new InvalidOperationException("Окно ещё не получило размер для скриншота.");

        using var bitmap = new RenderTargetBitmap(new PixelSize(width, height), new Vector(96, 96));
        // У прозрачных Acrylic-диалогов RenderTargetBitmap окна даёт пустой кадр — рендерим содержимое.
        if (window is DialogWindow && window.Content is Visual content)
            bitmap.Render(content);
        else
            bitmap.Render(window);
        bitmap.Save(path);
    }
}
