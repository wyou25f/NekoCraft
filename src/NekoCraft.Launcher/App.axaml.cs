using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using NekoCraft.Launcher.Models;
using NekoCraft.Launcher.Services;
using NekoCraft.Launcher.Theme;
using NekoCraft.Launcher.Views;

namespace NekoCraft.Launcher;

public partial class App : Application
{
    public static AppServices Services { get; private set; } = null!;
    public static new App Current => (App)Application.Current!;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
        {
            base.OnFrameworkInitializationCompleted();
            return;
        }

        var args = desktop.Args ?? Array.Empty<string>();
        var shots = args.Contains("--shots", StringComparer.OrdinalIgnoreCase);
        var selftest = args.Contains("--selftest", StringComparer.OrdinalIgnoreCase);
        var devMode = shots || selftest;

        Dispatcher.UIThread.UnhandledException += OnUiThreadUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, e) => WriteCrash(e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            WriteCrash(e.Exception);
            e.SetObserved();
        };
        desktop.Exit += (_, _) =>
        {
            try { Task.Run(() => Services.Settings.SaveAsync()).GetAwaiter().GetResult(); }
            catch { /* ignored */ }
        };

        Services = new AppServices();

        try
        {
            Services.Paths.Ensure();
            // Инициализация — в фоне, чтобы не блокировать UI-поток и не ловить дедлок на SynchronizationContext.
            Task.Run(() => Services.InitializeAsync()).GetAwaiter().GetResult();
            ThemeService.Apply(Services.Settings.Current.AccentName);
        }
        catch (Exception ex)
        {
            WriteCrash(ex);
            if (!devMode)
            {
                // Окно всё равно откроем: часть данных могла не загрузиться, но лаунчер должен показать ошибку.
                Services.Ui.ShowToast("Ошибка запуска", ex.Message, ToastKind.Error);
            }
        }

        var window = new MainWindow(Services);
        desktop.MainWindow = window;

        if (devMode)
        {
            window.Opened += async (_, _) =>
            {
                try
                {
                    if (shots)
                    {
                        await ScreenshotRunner.RunAsync(window, args);
                        Environment.Exit(0);
                    }
                    else
                    {
                        var code = await SelfTestRunner.RunAsync(window, args);
                        Environment.Exit(code);
                    }
                }
                catch (Exception ex)
                {
                    WriteCrash(ex);
                    Environment.Exit(-1);
                }
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static void OnUiThreadUnhandledException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        WriteCrash(e.Exception);
        try
        {
            if (Services is not null)
            {
                Services.Ui.ShowToast("Что-то пошло не так", e.Exception.Message, ToastKind.Error);
            }
            e.Handled = true;
        }
        catch
        {
            // Ничего не остаётся — оставляем исключение необработанным.
            e.Handled = false;
        }
    }

    internal static void WriteCrash(Exception? ex)
    {
        if (ex is null) return;
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NekoCraft", "logs");
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "launcher-errors.log"),
                $"\n[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n");
        }
        catch { /* ignored */ }
    }
}
