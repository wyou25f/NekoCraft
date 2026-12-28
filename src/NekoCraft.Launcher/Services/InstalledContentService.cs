using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

public enum InstalledKind
{
    Mod,
    ResourcePack,
    ShaderPack
}

/// <summary>Файл или папка мода/шейдера/ресурспака в выбранной сборке.</summary>
public sealed partial class InstalledItem : ObservableObject
{
    private static readonly IBrush ModBrush = new SolidColorBrush(Color.Parse("#2E9E5B"));
    private static readonly IBrush ModSoft = new SolidColorBrush(Color.Parse("#1F2E9E5B"));
    private static readonly IBrush ShaderBrush = new SolidColorBrush(Color.Parse("#A78BFA"));
    private static readonly IBrush ShaderSoft = new SolidColorBrush(Color.Parse("#1FA78BFA"));
    private static readonly IBrush PackBrush = new SolidColorBrush(Color.Parse("#7FB4E0"));
    private static readonly IBrush PackSoft = new SolidColorBrush(Color.Parse("#1F7FB4E0"));
    private static readonly IBrush MutedBrush = new SolidColorBrush(Color.Parse("#8B93A1"));
    private static readonly IBrush MutedSoft = new SolidColorBrush(Color.Parse("#1F8B93A1"));

    [ObservableProperty] private bool _isEnabled = true;

    public string FilePath { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string Version { get; set; } = "—";
    public InstalledKind Kind { get; set; }
    public long SizeBytes { get; set; }
    public DateTime ModifiedUtc { get; set; }
    public bool IsDirectory { get; set; }

    public bool IsDisabled => !IsEnabled;
    public string ToggleLabel => IsEnabled ? "Включён" : "Отключён";
    public string AuthorText => string.IsNullOrWhiteSpace(Author) ? "Автор не указан" : Author;
    public string VersionText => string.IsNullOrWhiteSpace(Version) ? "—" : Version;
    public string MetaText => $"{Fmt.Bytes(SizeBytes)} · {ModifiedUtc.ToLocalTime():dd.MM.yyyy}";

    public string KindLabel => Kind switch
    {
        InstalledKind.ShaderPack => "Шейдер",
        InstalledKind.ResourcePack => "Ресурспак",
        _ => "Мод"
    };

    public string KindGlyph => Kind switch
    {
        InstalledKind.ShaderPack => "shaders",
        InstalledKind.ResourcePack => "resourcepack",
        _ => "mods"
    };

    public IBrush KindBrush => IsEnabled
        ? Kind switch
        {
            InstalledKind.ShaderPack => ShaderBrush,
            InstalledKind.ResourcePack => PackBrush,
            _ => ModBrush
        }
        : MutedBrush;

    public IBrush KindSoftBrush => IsEnabled
        ? Kind switch
        {
            InstalledKind.ShaderPack => ShaderSoft,
            InstalledKind.ResourcePack => PackSoft,
            _ => ModSoft
        }
        : MutedSoft;

    public string FileBadge => Path.GetExtension(FileName.TrimEnd()).TrimStart('.').ToUpperInvariant() is { Length: > 0 } ext ? ext : "DIR";

    partial void OnIsEnabledChanged(bool value)
    {
        OnPropertyChanged(nameof(IsDisabled));
        OnPropertyChanged(nameof(ToggleLabel));
        OnPropertyChanged(nameof(KindBrush));
        OnPropertyChanged(nameof(KindSoftBrush));
    }

    public void RaiseFileChanged()
    {
        OnPropertyChanged(nameof(FilePath));
        OnPropertyChanged(nameof(FileName));
        OnPropertyChanged(nameof(FileBadge));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(AuthorText));
        OnPropertyChanged(nameof(VersionText));
        OnPropertyChanged(nameof(MetaText));
    }
}

/// <summary>Сканирует папки сборки (mods, resourcepacks, shaderpacks), читает метаданные и умеет включать/выключать/удалять файлы.</summary>
public sealed class InstalledContentService
{
    private static readonly Regex VersionSuffix = new(
        @"^(?<name>.+?)[-_ ]v?(?<ver>\d+\.\d+(?:\.\d+)*(?:[-+._][A-Za-z0-9._+-]+)?)$",
        RegexOptions.Compiled);

    public List<InstalledItem> Scan(GameInstance instance)
    {
        var result = new List<InstalledItem>();
        ScanFolder(instance.ModsDirectory, InstalledKind.Mod, result);
        ScanFolder(instance.ResourcePacksDirectory, InstalledKind.ResourcePack, result);
        ScanFolder(instance.ShaderPacksDirectory, InstalledKind.ShaderPack, result);
        return result
            .OrderByDescending(i => i.IsEnabled)
            .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private static void ScanFolder(string? directory, InstalledKind kind, List<InstalledItem> result)
    {
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory)) return;

        foreach (var entry in EnumerateEntries(directory))
        {
            try
            {
                var isDir = Directory.Exists(entry);
                var rawName = Path.GetFileName(entry);
                var enabled = !rawName.EndsWith(".disabled", StringComparison.OrdinalIgnoreCase);
                var baseName = enabled ? rawName : rawName[..^".disabled".Length];
                string? displayFile;
                if (isDir)
                {
                    displayFile = baseName;
                    if (kind == InstalledKind.Mod) continue;
                }
                else
                {
                    var ext = Path.GetExtension(baseName);
                    if (!ext.Equals(".jar", StringComparison.OrdinalIgnoreCase)
                        && !ext.Equals(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                    displayFile = baseName;
                }

                var meta = ReadMetadata(entry, isDir, kind, baseName);
                var modified = isDir ? Directory.GetLastWriteTimeUtc(entry) : File.GetLastWriteTimeUtc(entry);
                result.Add(new InstalledItem
                {
                    FilePath = entry,
                    FileName = displayFile,
                    Name = string.IsNullOrWhiteSpace(meta.Name) ? meta.FallbackName : meta.Name,
                    Author = meta.Author,
                    Version = string.IsNullOrWhiteSpace(meta.Version) ? "—" : meta.Version,
                    Kind = kind,
                    IsEnabled = enabled,
                    IsDirectory = isDir,
                    SizeBytes = isDir ? FolderSize(new DirectoryInfo(entry)) : new FileInfo(entry).Length,
                    ModifiedUtc = modified
                });
            }
            catch
            {
                // Повреждённый или недоступный файл просто пропускаем.
            }
        }
    }

    private static IEnumerable<string> EnumerateEntries(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory))
            yield return file;
        foreach (var dir in Directory.EnumerateDirectories(directory))
            yield return dir;
    }

    private static long FolderSize(DirectoryInfo dir)
    {
        try
        {
            return dir.EnumerateFiles("*", SearchOption.AllDirectories).Sum(f =>
            {
                try { return f.Length; } catch { return 0L; }
            });
        }
        catch
        {
            return 0;
        }
    }

    private sealed class Meta
    {
        public string Name { get; set; } = string.Empty;
        public string Author { get; set; } = string.Empty;
        public string Version { get; set; } = string.Empty;
        public string FallbackName { get; set; } = string.Empty;
    }

    private static Meta ReadMetadata(string path, bool isDirectory, InstalledKind kind, string baseName)
    {
        var meta = new Meta { FallbackName = FromFileName(baseName) };
        try
        {
            if (kind == InstalledKind.Mod) ReadModMetadata(path, isDirectory, meta);
            else ReadPackMetadata(path, isDirectory, meta);
        }
        catch
        {
            // Метаданные не обязательны — остаётся имя из файла.
        }
        return meta;
    }

    private static string FromFileName(string baseName)
    {
        var stem = baseName;
        foreach (var ext in new[] { ".jar", ".zip" })
            if (stem.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                stem = stem[..^ext.Length];
        return stem;
    }

    private static string? ReadTextFromZip(string path, string entryName)
    {
        try
        {
            using var archive = ZipFile.OpenRead(path);
            var entry = archive.Entries.FirstOrDefault(e =>
                string.Equals(e.FullName.Replace('\\', '/'), entryName, StringComparison.OrdinalIgnoreCase));
            if (entry is null) return null;
            using var reader = new StreamReader(entry.Open());
            return reader.ReadToEnd();
        }
        catch
        {
            return null;
        }
    }

    private static string? ReadTextFromDirectory(string path, string fileName)
    {
        try
        {
            var file = Directory.EnumerateFiles(path, "*", SearchOption.TopDirectoryOnly)
                .FirstOrDefault(f => string.Equals(Path.GetFileName(f), fileName, StringComparison.OrdinalIgnoreCase));
            return file is null ? null : File.ReadAllText(file);
        }
        catch
        {
            return null;
        }
    }

    private static void ReadModMetadata(string path, bool isDirectory, Meta meta)
    {
        string? Read(string name) => isDirectory ? ReadTextFromDirectory(path, name) : ReadTextFromZip(path, name);

        var fabric = Read("fabric.mod.json");
        if (!string.IsNullOrWhiteSpace(fabric))
        {
            using var doc = JsonDocument.Parse(fabric);
            var root = doc.RootElement;
            meta.Name = GetString(root, "name");
            meta.Version = GetString(root, "version");
            meta.Author = ReadAuthors(root, "authors");
            if (!string.IsNullOrWhiteSpace(meta.Name)) return;
        }

        var quilt = Read("quilt.mod.json");
        if (!string.IsNullOrWhiteSpace(quilt))
        {
            using var doc = JsonDocument.Parse(quilt);
            if (doc.RootElement.TryGetProperty("quilt_loader", out var loader)
                && loader.TryGetProperty("metadata", out var md))
            {
                meta.Name = GetString(md, "name");
                meta.Version = GetString(md, "version");
                meta.Author = ReadAuthors(md, "contributors");
                if (!string.IsNullOrWhiteSpace(meta.Name)) return;
            }
        }

        foreach (var tomlName in new[] { "META-INF/neoforge.mods.toml", "META-INF/mods.toml" })
        {
            var toml = Read(tomlName);
            if (string.IsNullOrWhiteSpace(toml)) continue;
            meta.Name = MatchToml(toml, "displayName");
            if (string.IsNullOrWhiteSpace(meta.Name)) meta.Name = MatchToml(toml, "name");
            meta.Version = StripRange(MatchToml(toml, "version"));
            meta.Author = MatchToml(toml, "authors");
            if (string.IsNullOrWhiteSpace(meta.Author))
            {
                var list = Regex.Match(toml, @"authorList\s*=\s*\[(?<v>[^\]]*)\]", RegexOptions.Singleline);
                if (list.Success)
                    meta.Author = string.Join(", ", Regex.Matches(list.Groups["v"].Value, "\"([^\"]+)\"").Select(m => m.Groups[1].Value));
            }
            if (string.IsNullOrWhiteSpace(meta.Name)) meta.Name = MatchToml(toml, "modId");
            if (!string.IsNullOrWhiteSpace(meta.Name)) return;
        }

        var manifest = Read("META-INF/MANIFEST.MF");
        if (!string.IsNullOrWhiteSpace(manifest))
        {
            meta.Name = ManifestValue(manifest, "Implementation-Title") ?? string.Empty;
            meta.Version = ManifestValue(manifest, "Implementation-Version") ?? ManifestValue(manifest, "Specification-Version") ?? string.Empty;
            meta.Author = ManifestValue(manifest, "Implementation-Vendor") ?? string.Empty;
        }

        if (string.IsNullOrWhiteSpace(meta.Name))
        {
            var match = VersionSuffix.Match(meta.FallbackName);
            if (match.Success)
            {
                meta.Name = match.Groups["name"].Value.Trim(' ', '-', '_');
                if (string.IsNullOrWhiteSpace(meta.Version)) meta.Version = match.Groups["ver"].Value;
            }
            else
            {
                meta.Name = meta.FallbackName;
            }
        }
    }

    private static void ReadPackMetadata(string path, bool isDirectory, Meta meta)
    {
        string? Read(string name) => isDirectory ? ReadTextFromDirectory(path, name) : ReadTextFromZip(path, name);

        var mcmeta = Read("pack.mcmeta");
        if (!string.IsNullOrWhiteSpace(mcmeta))
        {
            try
            {
                using var doc = JsonDocument.Parse(mcmeta);
                if (doc.RootElement.TryGetProperty("pack", out var pack))
                {
                    if (pack.TryGetProperty("description", out var desc))
                    {
                        if (desc.ValueKind == JsonValueKind.String) meta.Name = desc.GetString() ?? string.Empty;
                        else if (desc.ValueKind == JsonValueKind.Object && desc.TryGetProperty("text", out var text))
                            meta.Name = text.GetString() ?? string.Empty;
                    }
                    if (meta.Name.Length > 64) meta.Name = meta.Name[..64].Trim();
                    if (pack.TryGetProperty("pack_format", out var fmt) && fmt.ValueKind == JsonValueKind.Number)
                        meta.Version = $"MC {fmt.GetInt32()}";
                }
            }
            catch
            {
                // Некорректный pack.mcmeta — используем имя файла.
            }
        }

        if (string.IsNullOrWhiteSpace(meta.Name))
        {
            var match = VersionSuffix.Match(meta.FallbackName);
            if (match.Success)
            {
                meta.Name = match.Groups["name"].Value.Trim(' ', '-', '_');
                if (string.IsNullOrWhiteSpace(meta.Version)) meta.Version = match.Groups["ver"].Value;
            }
            else
            {
                meta.Name = meta.FallbackName;
            }
        }

        if (string.IsNullOrWhiteSpace(meta.Author))
        {
            var manifest = Read("META-INF/MANIFEST.MF");
            if (!string.IsNullOrWhiteSpace(manifest))
                meta.Author = ManifestValue(manifest, "Implementation-Vendor") ?? ManifestValue(manifest, "Author") ?? string.Empty;
        }
    }

    private static string GetString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static string ReadAuthors(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var authors) || authors.ValueKind != JsonValueKind.Array) return string.Empty;
        var list = new List<string>();
        foreach (var author in authors.EnumerateArray())
        {
            if (author.ValueKind == JsonValueKind.String)
            {
                var s = author.GetString();
                if (!string.IsNullOrWhiteSpace(s)) list.Add(s);
            }
            else if (author.ValueKind == JsonValueKind.Object)
            {
                var s = GetString(author, "name");
                if (!string.IsNullOrWhiteSpace(s)) list.Add(s);
            }
        }
        return string.Join(", ", list);
    }

    private static string MatchToml(string toml, string key)
    {
        var match = Regex.Match(toml, $@"^\s*{Regex.Escape(key)}\s*=\s*""(?<v>[^""]*)""", RegexOptions.Multiline);
        return match.Success ? match.Groups["v"].Value.Trim() : string.Empty;
    }

    private static string StripRange(string version)
        => string.IsNullOrWhiteSpace(version) ? string.Empty : version.Trim().TrimStart('[', '(').TrimEnd(']', ')').Trim();

    private static string? ManifestValue(string manifest, string key)
    {
        foreach (var line in manifest.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith(key + ":", StringComparison.OrdinalIgnoreCase))
            {
                var value = trimmed[(key.Length + 1)..].Trim();
                if (value.Length > 0) return value;
            }
        }
        return null;
    }

    public Task SetEnabledAsync(InstalledItem item, bool enabled)
    {
        if (item.IsEnabled == enabled) return Task.CompletedTask;
        var current = item.FilePath;
        if (!File.Exists(current) && !Directory.Exists(current))
            throw new FileNotFoundException("Файл не найден", current);
        var target = enabled
            ? current[..^".disabled".Length]
            : current + ".disabled";
        if (Directory.Exists(current)) Directory.Move(current, target);
        else File.Move(current, target);
        item.FilePath = target;
        item.IsEnabled = enabled;
        item.RaiseFileChanged();
        return Task.CompletedTask;
    }

    public Task DeleteAsync(InstalledItem item)
    {
        var path = item.FilePath;
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        else if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
    }
}
