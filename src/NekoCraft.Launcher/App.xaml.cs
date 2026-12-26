using System.IO;
using System.Windows;
using System.Windows.Threading;
using NekoCraft.Launcher.Services;
using NekoCraft.Launcher.Theme;

namespace NekoCraft.Launcher;

public partial class App : Application
{
    public static new App Current => (App)Application.Current;
    public AppServices Services { get; } = new();
    public static UIService Ui => Current.Services.Ui;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) => WriteCrash(args.ExceptionObject as Exception);

        try
        {
            var devMode = e.Args.Contains("--shots", StringComparer.OrdinalIgnoreCase)
                          || e.Args.Contains("--selftest", StringComparer.OrdinalIgnoreCase);
            SplashWindow? splash = null;
            if (!devMode)
            {
                splash = new SplashWindow();
                splash.Show();
                await Task.Delay(240);
                splash.SetStage("Читаем настройки и сборки…", 24);
            }

            Services.Paths.Ensure();
            await Services.InitializeAsync();
            if (splash is not null) splash.SetStage("Применяем любимый акцент…", 62);
            ThemeManager.ApplyAccent(Services.Settings.Current.AccentName);
            ThemeManager.ApplyMotion(Services.Settings.Current.MotionLevel);
            if (splash is not null)
            {
                splash.SetStage("Будим котика…", 86);
                await Task.Delay(320);
            }

            var window = new MainWindow(Services);
            MainWindow = window;
            Services.Ui.Attach(window);
            if (devMode) window.SkipExitAnimation = true;
            if (splash is not null)
            {
                splash.SetStage("Распахиваем окно…", 96);
                await Task.Delay(240);
                await splash.CloseAnimatedAsync();
            }
            window.Show();

            if (e.Args.Contains("--shots", StringComparer.OrdinalIgnoreCase))
            {
                await ScreenshotRunner.RunAsync(window, e.Args);
            }
            else if (e.Args.Contains("--selftest", StringComparer.OrdinalIgnoreCase))
            {
                var code = await SelfTestRunner.RunAsync(window, e.Args);
                Shutdown(code);
            }
        }
        catch (Exception ex)
        {
            WriteCrash(ex);
            MessageBox.Show(
                "Не удалось запустить NekoCraft.\n\n" + ex.Message,
                "NekoCraft",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(-1);
        }
    }

    protected override async void OnExit(ExitEventArgs e)
    {
        try { await Services.Settings.SaveAsync(); }
        catch { /* ignored */ }
        base.OnExit(e);
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        WriteCrash(e.Exception);
        try
        {
            Services.Ui.ShowToast("Что-то пошло не так", e.Exception.Message, Models.ToastKind.Error);
            e.Handled = true;
        }
        catch
        {
            MessageBox.Show(e.Exception.Message, "NekoCraft", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    internal static void WriteCrash(Exception? ex)
    {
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
