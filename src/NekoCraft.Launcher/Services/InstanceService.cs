using System.Collections.ObjectModel;
using System.Text;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

public sealed class InstanceService
{
    private readonly AppPaths _paths;
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    private GameInstance? _selected;

    public ObservableCollection<GameInstance> Instances { get; } = new();
    public GameInstance? Selected
    {
        get => _selected;
        set
        {
            if (ReferenceEquals(_selected, value)) return;
            _selected = value;
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? SelectionChanged;
    public event EventHandler? CollectionChanged;

    public InstanceService(AppPaths paths)
    {
        _paths = paths;
        GameInstance.SetAppPaths(paths);
    }

    public async Task LoadAsync()
    {
        var state = await JsonFile.ReadAsync<InstancesState>(_paths.InstancesFile);
        if (state?.Instances is not { Count: > 0 })
        {
            foreach (var seed in CreateSeeds()) Instances.Add(seed);
            Selected = Instances.FirstOrDefault();
            await SaveAsync();
        }
        else
        {
            foreach (var inst in state.Instances)
            {
                if (string.IsNullOrWhiteSpace(inst.DirectoryName)) inst.DirectoryName = MakeDirectoryName(inst.Name, inst.Id);
                if (inst.CreatedUtc == default) inst.CreatedUtc = DateTime.UtcNow;
                Instances.Add(inst);
            }
            Selected = Instances.FirstOrDefault(i => i.Id == state.SelectedId) ?? Instances.FirstOrDefault();
        }

        foreach (var inst in Instances) EnsureFolders(inst);
    }

    public void EnsureFolders(GameInstance instance)
    {
        foreach (var dir in new[]
                 {
                     instance.GameRoot, instance.ModsDirectory, instance.ResourcePacksDirectory,
                     instance.ShaderPacksDirectory, instance.SavesDirectory, instance.LogsDirectory,
                     Path.Combine(instance.GameRoot, "config"),
                     Path.Combine(instance.GameRoot, "versions"),
                     Path.Combine(instance.GameRoot, "libraries")
                 })
        {
            Directory.CreateDirectory(dir);
        }
    }

    public async Task AddAsync(GameInstance instance)
    {
        if (string.IsNullOrWhiteSpace(instance.Id)) instance.Id = Guid.NewGuid().ToString("N");
        instance.DirectoryName = MakeDirectoryName(instance.Name, instance.Id);
        var suffix = 2;
        while (Instances.Any(i => string.Equals(i.DirectoryName, instance.DirectoryName, StringComparison.OrdinalIgnoreCase)))
            instance.DirectoryName = MakeDirectoryName(instance.Name, instance.Id) + "-" + suffix++;
        EnsureFolders(instance);
        Instances.Add(instance);
        Selected = instance;
        await SaveAsync();
        CollectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task UpdateAsync(GameInstance instance)
    {
        EnsureFolders(instance);
        await SaveAsync();
        CollectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task DeleteAsync(GameInstance instance)
    {
        var index = Instances.IndexOf(instance);
        Instances.Remove(instance);
        if (ReferenceEquals(Selected, instance))
            Selected = Instances.ElementAtOrDefault(Math.Min(index, Instances.Count - 1)) ?? Instances.FirstOrDefault();

        try
        {
            var root = Path.GetFullPath(_paths.InstancesRoot);
            var rootPrefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
            var target = Path.GetFullPath(Path.Combine(root, instance.DirectoryName ?? string.Empty));
            var inside = target.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) &&
                         !string.Equals(target, root, StringComparison.OrdinalIgnoreCase);
            if (inside && Directory.Exists(target))
            {
                for (var attempt = 0; attempt < 3; attempt++)
                {
                    try
                    {
                        Directory.Delete(target, true);
                        break;
                    }
                    catch (IOException) when (attempt < 2)
                    {
                        await Task.Delay(250);
                    }
                }
            }
        }
        catch { /* файлы могут быть заняты игрой — метаданные уже удалены */ }

        await SaveAsync();
        CollectionChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task SaveAsync()
    {
        await _saveGate.WaitAsync();
        try
        {
            await JsonFile.WriteAsync(_paths.InstancesFile, new InstancesState
            {
                SelectedId = Selected?.Id,
                Instances = Instances.ToList()
            });
        }
        finally
        {
            _saveGate.Release();
        }
    }

    public async Task RefreshStatsAsync(GameInstance instance)
    {
        var result = await Task.Run(() => ScanStats(instance));
        instance.ModsCount = result.Mods;
        instance.ResourcePacksCount = result.ResourcePacks;
        instance.WorldsCount = result.Worlds;
        instance.DiskBytes = result.DiskBytes;
    }

    public InstanceStats ScanStats(GameInstance instance)
    {
        try
        {
            EnsureFolders(instance);
            var mods = CountFiles(instance.ModsDirectory, "*.jar");
            var packs = CountFiles(instance.ResourcePacksDirectory, "*.zip");
            var worlds = SafeEnumerateDirectories(instance.SavesDirectory).Count();
            return new InstanceStats
            {
                Mods = mods,
                ResourcePacks = packs,
                Worlds = worlds,
                DiskBytes = DirectorySize(instance.GameRoot)
            };
        }
        catch
        {
            return new InstanceStats();
        }
    }

    public static int CountFiles(string directory, string pattern)
        => !Directory.Exists(directory) ? 0 : SafeEnumerateFiles(directory, pattern).Count();

    private static IEnumerable<string> SafeEnumerateFiles(string directory, string pattern)
    {
        try
        {
            return Directory.EnumerateFiles(directory, pattern, new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = false,
                MatchCasing = MatchCasing.CaseInsensitive
            }).ToList();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private static IEnumerable<string> SafeEnumerateDirectories(string directory)
    {
        try
        {
            return Directory.EnumerateDirectories(directory, "*", new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = false
            }).ToList();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    public static long DirectorySize(string directory)
    {
        if (!Directory.Exists(directory)) return 0;
        try
        {
            return Directory.EnumerateFiles(directory, "*", new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = true
            }).Sum(f =>
            {
                try { return new FileInfo(f).Length; }
                catch { return 0; }
            });
        }
        catch
        {
            return 0;
        }
    }

    public static string MakeDirectoryName(string name, string id)
    {
        var map = new Dictionary<char, string>
        {
            ['а'] = "a", ['б'] = "b", ['в'] = "v", ['г'] = "g", ['д'] = "d", ['е'] = "e", ['ё'] = "e",
            ['ж'] = "zh", ['з'] = "z", ['и'] = "i", ['й'] = "y", ['к'] = "k", ['л'] = "l", ['м'] = "m",
            ['н'] = "n", ['о'] = "o", ['п'] = "p", ['р'] = "r", ['с'] = "s", ['т'] = "t", ['у'] = "u",
            ['ф'] = "f", ['х'] = "h", ['ц'] = "ts", ['ч'] = "ch", ['ш'] = "sh", ['щ'] = "sch", ['ъ'] = "",
            ['ы'] = "y", ['ь'] = "", ['э'] = "e", ['ю'] = "yu", ['я'] = "ya"
        };
        var sb = new StringBuilder();
        foreach (var raw in name.ToLowerInvariant())
        {
            if (raw is >= 'a' and <= 'z' or >= '0' and <= '9') sb.Append(raw);
            else if (raw is '-' or '_') sb.Append(raw);
            else if (map.TryGetValue(raw, out var tr)) sb.Append(tr);
            else if (char.IsWhiteSpace(raw)) sb.Append('-');
            else if (raw is >= 'а' and <= 'я') sb.Append(map.GetValueOrDefault(raw, ""));
            if (sb.Length >= 28) break;
        }
        var slug = sb.ToString().Trim('-', '_');
        if (string.IsNullOrWhiteSpace(slug)) slug = "instance";
        var shortId = new string((id ?? Guid.NewGuid().ToString("N")).Where(char.IsLetterOrDigit).TakeLast(4).ToArray());
        return $"{slug}-{shortId}";
    }

    private static IEnumerable<GameInstance> CreateSeeds()
    {
        var now = DateTime.UtcNow;
        yield return new GameInstance
        {
            Name = "Выживание",
            DirectoryName = "survival-" + Guid.NewGuid().ToString("N")[..4],
            MinecraftVersion = "1.21.4",
            Loader = LoaderKind.Vanilla,
            IconStyle = 0,
            Note = "Тёплый ванильный мир для неспешных вечеров.",
            CreatedUtc = now.AddDays(-18)
        };
        yield return new GameInstance
        {
            Name = "Техно-магия",
            DirectoryName = "techno-" + Guid.NewGuid().ToString("N")[..4],
            MinecraftVersion = "1.20.1",
            Loader = LoaderKind.Forge,
            LoaderVersion = "47.4.28",
            IconStyle = 2,
            Note = "Forge-сборка для машин, магии и автоматизации.",
            CreatedUtc = now.AddDays(-34)
        };
        yield return new GameInstance
        {
            Name = "Креатив",
            DirectoryName = "creative-" + Guid.NewGuid().ToString("N")[..4],
            MinecraftVersion = "1.21.4",
            Loader = LoaderKind.Fabric,
            IconStyle = 4,
            Note = "Лёгкая Fabric-сборка для экспериментов.",
            CreatedUtc = now.AddDays(-6)
        };
    }
}
