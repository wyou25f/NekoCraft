using System.Text.Json.Serialization;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Models;

public enum LoaderKind
{
    Vanilla,
    Forge,
    Fabric,
    OptiFine,
    NeoForge,
    ForgeOptiFine,
    Quilt,
    LiteLoader
}

public static class LoaderInfo
{
    public static string Display(this LoaderKind kind) => kind switch
    {
        LoaderKind.Forge => "Forge",
        LoaderKind.NeoForge => "NeoForge",
        LoaderKind.Fabric => "Fabric",
        LoaderKind.OptiFine => "OptiFine",
        LoaderKind.ForgeOptiFine => "Forge + OptiFine",
        LoaderKind.Quilt => "Quilt",
        LoaderKind.LiteLoader => "LiteLoader",
        _ => "Vanilla"
    };

    public static string Slug(this LoaderKind kind) => kind switch
    {
        LoaderKind.Forge => "forge",
        LoaderKind.NeoForge => "neoforge",
        LoaderKind.Fabric => "fabric",
        LoaderKind.Quilt => "quilt",
        LoaderKind.LiteLoader => "liteloader",
        LoaderKind.ForgeOptiFine => "forge",
        _ => "minecraft"
    };

    /// <summary>OptiFine и LiteLoader — не загрузчики модов в общем каталоге. Моды работают с Forge/NeoForge/Fabric/Quilt.</summary>
    public static bool SupportsMods(this LoaderKind kind)
        => kind is LoaderKind.Forge or LoaderKind.NeoForge or LoaderKind.Fabric or LoaderKind.Quilt or LoaderKind.ForgeOptiFine;

    public static bool IsForgeFamily(this LoaderKind kind)
        => kind is LoaderKind.Forge or LoaderKind.NeoForge or LoaderKind.ForgeOptiFine;

    public static bool UsesOptiFine(this LoaderKind kind)
        => kind is LoaderKind.OptiFine or LoaderKind.ForgeOptiFine;

    public static string DisplayLoaderVersion(this LoaderKind kind, string? version, string? optiFineVersion = null)
    {
        if (kind == LoaderKind.ForgeOptiFine)
        {
            var forge = string.IsNullOrWhiteSpace(version) ? "Forge" : $"Forge {version}";
            var opti = DisplayOptiFineSpec(optiFineVersion);
            return string.IsNullOrWhiteSpace(opti) ? forge : $"{forge} + {opti}";
        }

        if (string.IsNullOrWhiteSpace(version)) return kind.Display();
        if (kind == LoaderKind.OptiFine) return DisplayOptiFineSpec(version);
        return $"{kind.Display()} {version}";
    }

    public static string DisplayOptiFineSpec(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec)) return "OptiFine";
        var parts = spec.Split('/', 2);
        return parts.Length == 2
            ? $"OptiFine {parts[0].Replace('_', ' ')} {parts[1]}"
            : $"OptiFine {spec}";
    }
}

public sealed class GameInstance : ObservableModel
{
    private string _name = string.Empty;
    private string _minecraftVersion = "1.21.4";
    private LoaderKind _loader;
    private string? _loaderVersion;
    private string? _optiFineVersion;
    private int _iconStyle;
    private int _coverPreset;
    private string? _coverPath;
    private string? _note;
    private DateTime? _lastPlayedUtc;
    private int? _memoryMb;
    private string? _javaPath;
    private bool _useGlobalJvm = true;
    private string? _jvmPresetId;
    private string? _jvmArgsOverride;
    private int _modsCount;
    private int _resourcePacksCount;
    private int _worldsCount;
    private bool _isInstalled;
    private bool _isCheckingInstall;
    private long _diskBytes;

    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string DirectoryName { get; set; } = string.Empty;

    public string Name
    {
        get => _name;
        set { if (Set(ref _name, value)) OnPropertyChanged(nameof(Initials)); }
    }

    public string MinecraftVersion
    {
        get => _minecraftVersion;
        set { if (Set(ref _minecraftVersion, value)) Raise(nameof(VersionChip), nameof(FullVersionText)); }
    }

    public LoaderKind Loader
    {
        get => _loader;
        set { if (Set(ref _loader, value)) Raise(nameof(LoaderText), nameof(FullVersionText), nameof(SupportsMods)); }
    }

    public string? LoaderVersion
    {
        get => _loaderVersion;
        set { if (Set(ref _loaderVersion, value)) Raise(nameof(LoaderText), nameof(FullVersionText)); }
    }

    /// <summary>Версия OptiFine для комбинированной сборки Forge + OptiFine.</summary>
    public string? OptiFineVersion
    {
        get => _optiFineVersion;
        set { if (Set(ref _optiFineVersion, value)) Raise(nameof(LoaderText), nameof(FullVersionText)); }
    }

    public int IconStyle
    {
        get => _iconStyle;
        set { if (Set(ref _iconStyle, value)) OnPropertyChanged(nameof(IconStyleIndex)); }
    }

    /// <summary>Число 0..4, используемое градиентными кистями в UI.</summary>
    [JsonIgnore] public int IconStyleIndex => Math.Clamp(IconStyle, 0, 4);

    /// <summary>Встроенный пресет обложки (0 — фирменный акцентный, 1..5 — цветные градиенты).</summary>
    public int CoverPreset
    {
        get => _coverPreset;
        set { if (Set(ref _coverPreset, value)) Raise(nameof(EffectiveCoverPreset)); }
    }

    /// <summary>Имя файла своей обложки внутри папки сборки (например, cover.png).</summary>
    public string? CoverPath
    {
        get => _coverPath;
        set { if (Set(ref _coverPath, value)) Raise(nameof(HasCoverImage)); }
    }

    [JsonIgnore] public bool HasCoverImage => !string.IsNullOrWhiteSpace(CoverPath);
    [JsonIgnore] public int EffectiveCoverPreset => HasCoverImage ? 0 : Math.Clamp(CoverPreset, 0, 5);

    public string? Note
    {
        get => _note;
        set { if (Set(ref _note, value)) OnPropertyChanged(nameof(HasNote)); }
    }

    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? LastPlayedUtc
    {
        get => _lastPlayedUtc;
        set { if (Set(ref _lastPlayedUtc, value)) Raise(nameof(LastPlayedText)); }
    }

    public int? MemoryMb
    {
        get => _memoryMb;
        set { if (Set(ref _memoryMb, value)) Raise(nameof(MemoryOverrideText)); }
    }

    public string? JavaPath
    {
        get => _javaPath;
        set { if (Set(ref _javaPath, value)) Raise(nameof(JavaOverrideText)); }
    }

    public bool UseGlobalJvm
    {
        get => _useGlobalJvm;
        set { if (Set(ref _useGlobalJvm, value)) Raise(nameof(JvmText), nameof(HasJvmOverride)); }
    }

    public string? JvmPresetId
    {
        get => _jvmPresetId;
        set => Set(ref _jvmPresetId, value);
    }

    public string? JvmArgsOverride
    {
        get => _jvmArgsOverride;
        set { if (Set(ref _jvmArgsOverride, value)) Raise(nameof(JvmText), nameof(HasJvmOverride)); }
    }

    [JsonIgnore] public bool HasJvmOverride => !UseGlobalJvm;
    [JsonIgnore] public string JvmText => UseGlobalJvm ? "Глобальные JVM-аргументы" : "Свои JVM-аргументы";
    [JsonIgnore] public string MemoryOverrideText => MemoryMb is int mb ? $"{mb / 1024d:0.#} ГБ" : "Как в лаунчере";
    [JsonIgnore] public string JavaOverrideText => string.IsNullOrWhiteSpace(JavaPath) ? "Автоматически" : Path.GetFileName(Path.GetDirectoryName(JavaPath)) ?? "Своя Java";
    [JsonIgnore] public bool HasNote => !string.IsNullOrWhiteSpace(Note);
    [JsonIgnore] public bool SupportsMods => Loader.SupportsMods();
    [JsonIgnore] public bool UsesOptiFine => Loader.UsesOptiFine();
    [JsonIgnore] public string LoaderText => Loader.DisplayLoaderVersion(LoaderVersion, OptiFineVersion);
    [JsonIgnore] public string VersionChip => Loader == LoaderKind.Vanilla ? MinecraftVersion : $"{MinecraftVersion} · {Loader.Display()}";
    [JsonIgnore] public string FullVersionText => $"Minecraft {MinecraftVersion} · {LoaderText}";
    [JsonIgnore] public string LastPlayedText => Fmt.Ago(LastPlayedUtc);

    [JsonIgnore]
    public string Initials
    {
        get
        {
            var n = string.IsNullOrWhiteSpace(Name) ? "M" : Name.Trim();
            return n.Length >= 2 ? n[..2].ToUpperInvariant() : n.ToUpperInvariant();
        }
    }

    [JsonIgnore] public string GameRoot => Path.Combine(AppPathsRoot.InstancesRoot, DirectoryName);
    [JsonIgnore] public string ModsDirectory => Path.Combine(GameRoot, "mods");
    [JsonIgnore] public string ResourcePacksDirectory => Path.Combine(GameRoot, "resourcepacks");
    [JsonIgnore] public string ShaderPacksDirectory => Path.Combine(GameRoot, "shaderpacks");
    [JsonIgnore] public string SavesDirectory => Path.Combine(GameRoot, "saves");
    [JsonIgnore] public string LogsDirectory => Path.Combine(GameRoot, "logs");

    [JsonIgnore]
    public int ModsCount
    {
        get => _modsCount;
        set => Set(ref _modsCount, value);
    }

    [JsonIgnore]
    public int ResourcePacksCount
    {
        get => _resourcePacksCount;
        set => Set(ref _resourcePacksCount, value);
    }

    [JsonIgnore]
    public int WorldsCount
    {
        get => _worldsCount;
        set => Set(ref _worldsCount, value);
    }

    [JsonIgnore]
    public bool IsInstalled
    {
        get => _isInstalled;
        set { if (Set(ref _isInstalled, value)) Raise(nameof(InstallStateText), nameof(IsNotInstalled)); }
    }

    [JsonIgnore] public bool IsNotInstalled => !IsInstalled;

    [JsonIgnore]
    public bool IsCheckingInstall
    {
        get => _isCheckingInstall;
        set { if (Set(ref _isCheckingInstall, value)) OnPropertyChanged(nameof(InstallStateText)); }
    }

    [JsonIgnore]
    public string InstallStateText => IsCheckingInstall ? "Проверяем…" : IsInstalled ? "Основа скачана" : "Скачается при запуске";

    [JsonIgnore]
    public long DiskBytes
    {
        get => _diskBytes;
        set { if (Set(ref _diskBytes, value)) OnPropertyChanged(nameof(DiskText)); }
    }

    [JsonIgnore] public string DiskText => DiskBytes <= 0 ? "—" : Fmt.Bytes(DiskBytes);

    [JsonIgnore] public string ContentSummary => ModsCount == 0 && ResourcePacksCount == 0
        ? "Без модов"
        : $"{ModsCount} модов · {ResourcePacksCount} паков";

    public static void SetAppPaths(AppPaths paths) => AppPathsRoot = paths;

    private static AppPaths AppPathsRoot { get; set; } = new();
}

public sealed class InstancesState
{
    public string? SelectedId { get; set; }
    public List<GameInstance> Instances { get; set; } = new();
}

public sealed class InstanceStats
{
    public int Mods { get; init; }
    public int ResourcePacks { get; init; }
    public int Worlds { get; init; }
    public long DiskBytes { get; init; }
}
