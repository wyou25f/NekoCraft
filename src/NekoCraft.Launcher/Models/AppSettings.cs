using System.Text.Json.Serialization;

namespace NekoCraft.Launcher.Models;

public sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 1;
    public string Nickname { get; set; } = "Steve";
    public string JavaPath { get; set; } = string.Empty;
    public int MemoryMb { get; set; } = 4096;
    public string JvmPresetId { get; set; } = "balanced";
    public string JvmArgs { get; set; } = JvmPresets.Balanced.Args;
    public int MaxParallelDownloads { get; set; } = 6;
    public string AccentName { get; set; } = "mint";
    public bool ShowMascot { get; set; } = true;
    public bool HideLauncherOnPlay { get; set; } = true;
    public bool ShowConsoleOnLaunch { get; set; } = true;
    /// <summary>full · soft · off — скорость интерфейсных анимаций.</summary>
    public string MotionLevel { get; set; } = "full";
    public bool SaveWindowPlacement { get; set; } = true;
    public double WindowWidth { get; set; } = 1400;
    public double WindowHeight { get; set; } = 880;
    public bool WindowMaximized { get; set; }
    public string? LastSelectedInstanceId { get; set; }
    public bool CheckForNewsOnStartup { get; set; } = true;

    /// <summary>Client ID приложения Microsoft (публичный клиент, без секрета). Пусто — вход Microsoft выключен.</summary>
    public string MicrosoftClientId { get; set; } = string.Empty;
    /// <summary>Базовый URL каталога скинов на GitHub Pages (например, https://user.github.io/neko-skins).</summary>
    public string SkinSourceUrl { get; set; } = string.Empty;
    /// <summary>Client ID GitHub OAuth App для входа и публикации скинов через PR.</summary>
    public string GitHubClientId { get; set; } = string.Empty;
    /// <summary>Репозиторий каталога в формате owner/repo (для публикации скинов и плащей).</summary>
    public string GitHubRepo { get; set; } = string.Empty;
    /// <summary>Репозиторий обновлений лаунчера в формате owner/repo (GitHub Releases).</summary>
    public string UpdateRepo { get; set; } = UpdateServiceDefaults.Repo;
    public bool CheckUpdatesOnStartup { get; set; } = true;
    public string CurseForgeApiKey { get; set; } = string.Empty;
    /// <summary>Корень SkinNeko (raw GitHub): ветка online для Microsoft-аккаунтов, offline для остальных.</summary>
    public string SkinNekoRoot { get; set; } = SkinNekoDefaults.Root;
}

public static class SkinNekoDefaults
{
    public const string Root = "https://raw.githubusercontent.com/wyou25f/SkinNeko";
    public const string Repo = "wyou25f/SkinNeko";
}

public static class UpdateServiceDefaults
{
    public const string Repo = "wyou25f/NekoCraft";
}

public sealed record JvmPreset(
    string Id,
    string Name,
    string Description,
    string Args,
    string Badge,
    bool IsCustom = false);

public static class JvmPresets
{
    public static readonly JvmPreset Balanced = new(
        "balanced",
        "Сбалансированный",
        "G1GC с короткими паузами. Хороший выбор почти для любой сборки.",
        "-XX:+UseG1GC -XX:+ParallelRefProcEnabled -XX:MaxGCPauseMillis=200 -XX:+UnlockExperimentalVMOptions -XX:+DisableExplicitGC -XX:G1NewSizePercent=30 -XX:G1MaxNewSizePercent=40 -XX:G1HeapRegionSize=8M -XX:G1ReservePercent=20 -XX:G1HeapWastePercent=5 -XX:G1MixedGCCountTarget=4 -XX:InitiatingHeapOccupancyPercent=15 -XX:G1MixedGCLiveThresholdPercent=90 -XX:G1RSetUpdatingPauseTimePercent=5 -XX:SurvivorRatio=32 -XX:MaxTenuringThreshold=1",
        "G1GC");

    public static readonly JvmPreset Performance = new(
        "performance",
        "Максимум FPS",
        "Флаги Aikar для больших сборок и стабильного тика сервера.",
        "-XX:+UseG1GC -XX:+ParallelRefProcEnabled -XX:MaxGCPauseMillis=200 -XX:+UnlockExperimentalVMOptions -XX:+DisableExplicitGC -XX:+AlwaysPreTouch -XX:G1NewSizePercent=30 -XX:G1MaxNewSizePercent=40 -XX:G1HeapRegionSize=8M -XX:G1ReservePercent=20 -XX:G1HeapWastePercent=5 -XX:G1MixedGCCountTarget=4 -XX:InitiatingHeapOccupancyPercent=15 -XX:G1MixedGCLiveThresholdPercent=90 -XX:G1RSetUpdatingPauseTimePercent=5 -XX:SurvivorRatio=32 -XX:+PerfDisableSharedMem -XX:MaxTenuringThreshold=1",
        "Aikar");

    public static readonly JvmPreset LowLatency = new(
        "zgc",
        "Минимум пауз",
        "ZGC для Java 21+. Плавнее при большом выделении памяти.",
        "-XX:+UseZGC -XX:+AlwaysPreTouch -XX:+UnlockExperimentalVMOptions",
        "ZGC · Java 21+");

    public static readonly JvmPreset Vanilla = new(
        "vanilla",
        "По умолчанию",
        "Без дополнительных флагов — только память и базовые параметры.",
        "",
        "Java");

    public static readonly JvmPreset Custom = new(
        "custom",
        "Свои аргументы",
        "Полный контроль. Аргументы добавляются к команде Java как есть.",
        "",
        "Custom",
        true);

    public static readonly IReadOnlyList<JvmPreset> All = new[] { Balanced, Performance, LowLatency, Vanilla, Custom };

    public static JvmPreset Find(string? id) => All.FirstOrDefault(p => p.Id == id) ?? Balanced;

    public static string DefaultArgs => Balanced.Args;
}

public static class AccentNames
{
    public const string Mint = "mint";
    public const string Violet = "violet";
    public const string Coral = "coral";
    public const string Aqua = "aqua";
    public const string Amber = "amber";
    public const string Sky = "sky";

    public static readonly string[] All = { Mint, Violet, Coral, Aqua, Amber, Sky };

    public static string Display(string? name) => name switch
    {
        Violet => "Лаванда",
        Coral => "Коралл",
        Aqua => "Аква",
        Amber => "Янтарь",
        Sky => "Небо",
        _ => "Мята"
    };
}

public static class MotionLevels
{
    public const string Full = "full";
    public const string Soft = "soft";
    public const string Off = "off";

    public static readonly string[] All = { Full, Soft, Off };

    public static string Display(string? value) => value switch
    {
        Soft => "Мягкие",
        Off => "Без анимаций",
        _ => "Плавные"
    };

    public static double Scale(string? value) => value switch
    {
        Soft => 0.55,
        Off => 0,
        _ => 1
    };
}

public enum ToastKind
{
    Info,
    Success,
    Warning,
    Error
}
