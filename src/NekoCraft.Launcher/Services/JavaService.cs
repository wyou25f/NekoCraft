using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

public sealed partial class JavaService
{
    private readonly AppPaths _paths;
    private readonly SettingsService _settings;
    private readonly SemaphoreSlim _detectGate = new(1, 1);
    private readonly List<JavaRuntime> _runtimes = new();
    private bool _detected;

    public IReadOnlyList<JavaRuntime> Runtimes => _runtimes;

    public JavaService(AppPaths paths, SettingsService settings)
    {
        _paths = paths;
        _settings = settings;
    }

    public async Task<IReadOnlyList<JavaRuntime>> DetectAsync(bool force = false, CancellationToken ct = default)
    {
        await _detectGate.WaitAsync(ct);
        try
        {
            if (_detected && !force) return _runtimes.ToList();
            _detected = true;
            var candidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            AddJavaFromEnvironment(candidates);
            foreach (var root in KnownRoots())
            {
                if (!Directory.Exists(root)) continue;
                ScanForJava(root, candidates, 0, 4);
            }

            var explicitPath = NormalizeJavaPath(_settings.Current.JavaPath);
            if (explicitPath is not null && File.Exists(explicitPath)) candidates.Add(explicitPath);

            var detected = new List<JavaRuntime>();
            foreach (var path in candidates)
            {
                ct.ThrowIfCancellationRequested();
                var runtime = await InspectAsync(path, ct);
                if (runtime is not null) detected.Add(runtime);
            }

            _runtimes.Clear();
            foreach (var runtime in detected
                         .GroupBy(r => r.Path, StringComparer.OrdinalIgnoreCase)
                         .Select(g => g.First())
                         .OrderByDescending(r => r.MajorVersion)
                         .ThenBy(r => r.Path))
            {
                _runtimes.Add(runtime);
            }

            return _runtimes.ToList();
        }
        finally
        {
            _detectGate.Release();
        }
    }

    private static void AddJavaFromEnvironment(ISet<string> candidates)
    {
        var home = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrWhiteSpace(home))
        {
            var java = Path.Combine(home, "bin", "java.exe");
            if (File.Exists(java)) candidates.Add(java);
        }

        var pathVar = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        foreach (var part in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var java = Path.Combine(part.Trim('"'), "java.exe");
                if (File.Exists(java)) candidates.Add(java);
            }
            catch { /* ignored */ }
        }
    }

    private IEnumerable<string> KnownRoots()
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        yield return Path.Combine(programFiles, "Java");
        yield return Path.Combine(programFiles, "Eclipse Adoptium");
        yield return Path.Combine(programFiles, "Microsoft");
        yield return Path.Combine(programFiles, "Zulu");
        yield return Path.Combine(programFiles, "Amazon Corretto");
        yield return Path.Combine(programFiles, "BellSoft");
        yield return Path.Combine(programFiles, "Semeru");
        yield return Path.Combine(programFilesX86, "Java");
        yield return Path.Combine(localAppData, "Programs", "Eclipse Adoptium");
        yield return _paths.JavaRoot;
    }

    private static void ScanForJava(string root, ISet<string> candidates, int depth, int maxDepth)
    {
        if (depth > maxDepth) return;
        try
        {
            var java = Path.Combine(root, "bin", "java.exe");
            if (File.Exists(java))
            {
                candidates.Add(java);
                return;
            }
            foreach (var dir in Directory.EnumerateDirectories(root))
            {
                var name = Path.GetFileName(dir);
                if (name.StartsWith('.') || name.Equals("cache", StringComparison.OrdinalIgnoreCase)) continue;
                ScanForJava(dir, candidates, depth + 1, maxDepth);
            }
        }
        catch { /* нет доступа */ }
    }

    public static string? NormalizeJavaPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            path = path.Trim().Trim('"');
            if (Directory.Exists(path))
            {
                var java = Path.Combine(path, "bin", "java.exe");
                if (File.Exists(java)) return java;
                var javaw = Path.Combine(path, "bin", "javaw.exe");
                if (File.Exists(javaw)) return javaw;
                var direct = Path.Combine(path, "java.exe");
                return File.Exists(direct) ? direct : null;
            }
            if (File.Exists(path))
            {
                if (Path.GetFileName(path).Equals("javaw.exe", StringComparison.OrdinalIgnoreCase))
                {
                    var java = Path.Combine(Path.GetDirectoryName(path)!, "java.exe");
                    return File.Exists(java) ? java : path;
                }
                return path;
            }
        }
        catch { /* ignored */ }
        return null;
    }

    public async Task<JavaRuntime?> InspectAsync(string path, CancellationToken ct = default)
    {
        var normalized = NormalizeJavaPath(path);
        if (normalized is null || !File.Exists(normalized)) return null;
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = normalized,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };
            psi.ArgumentList.Add("-version");
            using var process = Process.Start(psi);
            if (process is null) return null;
            var stdout = process.StandardOutput.ReadToEndAsync(ct);
            var stderr = process.StandardError.ReadToEndAsync(ct);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(true); } catch { /* ignored */ }
                return null;
            }
            var output = (await stderr) + "\n" + (await stdout);
            return ParseVersion(normalized, output);
        }
        catch
        {
            return null;
        }
    }

    private static JavaRuntime? ParseVersion(string path, string output)
    {
        var match = VersionRegex().Match(output);
        if (!match.Success) return null;
        var major = int.Parse(match.Groups[1].Value);
        if (major == 1 && int.TryParse(match.Groups[2].Value, out var legacy))
            major = legacy;

        var arch = output.Contains("64-Bit", StringComparison.OrdinalIgnoreCase) ? "64-бит" : "32-бит";
        var firstLine = output.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        var vendor = "Java";
        if (firstLine.Contains("Temurin", StringComparison.OrdinalIgnoreCase) || firstLine.Contains("Adoptium", StringComparison.OrdinalIgnoreCase))
            vendor = "Temurin";
        else if (firstLine.Contains("Microsoft", StringComparison.OrdinalIgnoreCase)) vendor = "Microsoft";
        else if (firstLine.Contains("Zulu", StringComparison.OrdinalIgnoreCase)) vendor = "Zulu";
        else if (firstLine.Contains("Corretto", StringComparison.OrdinalIgnoreCase)) vendor = "Corretto";
        else if (firstLine.Contains("OpenJDK", StringComparison.OrdinalIgnoreCase)) vendor = "OpenJDK";
        else if (firstLine.Contains("GraalVM", StringComparison.OrdinalIgnoreCase)) vendor = "GraalVM";

        var versionLine = VersionLineRegex().Match(output);
        return new JavaRuntime
        {
            Path = path,
            MajorVersion = major,
            VersionString = versionLine.Success ? versionLine.Groups[1].Value : major.ToString(),
            Vendor = vendor,
            Architecture = arch
        };
    }

    public async Task<JavaRuntime?> ResolveAsync(string? explicitPath, int requiredMajor, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            var normalized = NormalizeJavaPath(explicitPath);
            if (normalized is null || !File.Exists(normalized))
                throw new LaunchException("Выбранная Java не найдена. Проверьте путь в настройках лаунчера.");
            var existing = _runtimes.FirstOrDefault(r => string.Equals(r.Path, normalized, StringComparison.OrdinalIgnoreCase));
            if (existing is not null) return EnsureCompatible(existing, requiredMajor);
            var inspected = await InspectAsync(normalized, ct);
            if (inspected is not null)
            {
                _runtimes.Add(inspected);
                return EnsureCompatible(inspected, requiredMajor);
            }
            return new JavaRuntime { Path = normalized, MajorVersion = requiredMajor, Vendor = "Java" };
        }

        if (_runtimes.Count == 0) await DetectAsync(ct: ct);
        var exact = _runtimes.FirstOrDefault(r => r.MajorVersion == requiredMajor && r.Architecture.Contains("64"));
        if (exact is not null) return exact;

        // Старые версии Minecraft (1.12.2 и ниже) несовместимы с Java 9+ — не подставляем «что-то новее».
        if (requiredMajor <= 8)
        {
            var installed = _runtimes.Count == 0
                ? "Java не найдена"
                : "Найдено: " + string.Join(", ", _runtimes.Select(r => "Java " + r.MajorVersion).Distinct());
            throw new LaunchException(
                $"Для этой версии Minecraft нужна Java 8. {installed}. " +
                "Скачайте Java 8 в разделе «Настройки → Java».");
        }

        var newer = _runtimes.Where(r => r.MajorVersion >= requiredMajor)
            .OrderBy(r => r.MajorVersion)
            .ThenByDescending(r => r.Architecture.Contains("64"))
            .FirstOrDefault();
        if (newer is not null) return newer;

        var versions = _runtimes.Count == 0
            ? "Java не найдена"
            : "Подходящая версия не найдена: " + string.Join(", ", _runtimes.Select(r => "Java " + r.MajorVersion));
        throw new LaunchException(
            $"Для этой версии Minecraft нужна Java {requiredMajor}+. {versions}. " +
            "Установите Java в разделе «Настройки → Java и JVM».");
    }

    private static JavaRuntime EnsureCompatible(JavaRuntime runtime, int requiredMajor)
    {
        if (requiredMajor <= 8 && runtime.MajorVersion > 8)
            throw new LaunchException(
                $"Для этой версии Minecraft нужна Java 8, а выбрана Java {runtime.MajorVersion}. " +
                "Скачайте Java 8 в настройках или выберите «Автоматически».");
        if (requiredMajor > 8 && runtime.MajorVersion < requiredMajor)
            throw new LaunchException(
                $"Выбранная Java {runtime.MajorVersion} не подходит: нужна Java {requiredMajor}+. " +
                "Выберите «Автоматически» или другую Java в настройках.");
        return runtime;
    }

    /// <summary>Java для установщика Forge/OptiFine: подходит любая 64-битная Java 8+.</summary>
    public async Task<JavaRuntime> ResolveInstallerAsync(CancellationToken ct = default)
    {
        if (_runtimes.Count == 0) await DetectAsync(ct: ct);
        var runtime = _runtimes
            .Where(r => r.MajorVersion >= 8 && r.Architecture.Contains("64"))
            .OrderByDescending(r => r.MajorVersion)
            .FirstOrDefault();
        return runtime
               ?? throw new LaunchException(
                   "Для установки загрузчика нужна Java 8+ (64-бит). Скачайте Java в настройках.");
    }

    public async Task<JavaRuntime> InstallTemurinAsync(int major, DownloadManager downloads, CancellationToken ct = default)
    {
        var job = new DownloadJob
        {
            Title = $"Java {major}",
            Subtitle = "Eclipse Temurin JRE",
            Icon = DownloadIcon.Java
        };

        var target = Path.Combine(_paths.JavaRoot, $"temurin-{major}");
        var zip = Path.Combine(_paths.JavaRoot, $"temurin-{major}.zip");
        var url = $"https://api.adoptium.net/v3/binary/latest/{major}/ga/windows/x64/jre/hotspot/normal/eclipse";

        await downloads.RunAsync(job, async ctx =>
        {
            ctx.SetIndeterminate(true, "Скачиваем Java…");
            await ctx.DownloadFileAsync(url, zip);
            ctx.SetIndeterminate(true, "Распаковываем…");
            if (Directory.Exists(target)) Directory.Delete(target, true);
            Directory.CreateDirectory(target);
            await Task.Run(() => ZipFile.ExtractToDirectory(zip, target, true), ctx.Token);
            try { File.Delete(zip); } catch { /* ignored */ }
        });

        var java = EnumerateJavaExecutables(target).FirstOrDefault()
                   ?? throw new LaunchException("Java скачалась, но java.exe не найден. Попробуйте установить Java вручную.");
        var runtime = await InspectAsync(java, ct)
                      ?? throw new LaunchException("Не удалось проверить скачанную Java.");
        if (!_runtimes.Any(r => string.Equals(r.Path, runtime.Path, StringComparison.OrdinalIgnoreCase)))
            _runtimes.Add(runtime);
        return runtime;
    }

    private static IEnumerable<string> EnumerateJavaExecutables(string root)
    {
        try
        {
            return Directory.EnumerateFiles(root, "java.exe", SearchOption.AllDirectories)
                .Where(p => p.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }
        catch { return Array.Empty<string>(); }
    }

    [GeneratedRegex(@"version\s+""?(\d+)(?:\.(\d+))?", RegexOptions.IgnoreCase)]
    private static partial Regex VersionRegex();

    [GeneratedRegex(@"""?(\d+(?:\.\d+){1,3}(?:_\d+)?)""?", RegexOptions.IgnoreCase)]
    private static partial Regex VersionLineRegex();
}

public sealed class LaunchException : Exception
{
    public LaunchException(string message) : base(message) { }
    public LaunchException(string message, Exception inner) : base(message, inner) { }
}
