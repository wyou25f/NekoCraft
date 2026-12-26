using System.Text.Json.Serialization;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Models;

public enum CatalogKind
{
    Mod,
    ResourcePack,
    Shader,
    Modpack
}

public enum CatalogSource
{
    Modrinth,
    CurseForge,
    MinecraftInside
}

public static class CatalogSourceInfo
{
    public static string Title(this CatalogSource source) => source switch
    {
        CatalogSource.CurseForge => "CurseForge",
        CatalogSource.MinecraftInside => "Minecraft Inside",
        _ => "Modrinth"
    };

    public static string SiteUrl(this CatalogSource source) => source switch
    {
        CatalogSource.CurseForge => "https://www.curseforge.com/minecraft",
        CatalogSource.MinecraftInside => "https://minecraft-inside.ru/",
        _ => "https://modrinth.com/"
    };
}

public static class CatalogKindInfo
{
    public static string ProjectType(this CatalogKind kind) => kind switch
    {
        CatalogKind.Mod => "mod",
        CatalogKind.ResourcePack => "resourcepack",
        CatalogKind.Shader => "shader",
        CatalogKind.Modpack => "modpack",
        _ => "mod"
    };

    public static string Slug(this CatalogKind kind) => kind switch
    {
        CatalogKind.Mod => "mod",
        CatalogKind.ResourcePack => "resourcepack",
        CatalogKind.Shader => "shader",
        CatalogKind.Modpack => "modpack",
        _ => "mod"
    };

    public static string Accusative(this CatalogKind kind) => kind switch
    {
        CatalogKind.Mod => "мод",
        CatalogKind.ResourcePack => "ресурспак",
        CatalogKind.Shader => "шейдер",
        CatalogKind.Modpack => "модпак",
        _ => "файл"
    };

    public static string TitleCase(this CatalogKind kind) => kind switch
    {
        CatalogKind.Mod => "Мод",
        CatalogKind.ResourcePack => "Ресурспак",
        CatalogKind.Shader => "Шейдер",
        CatalogKind.Modpack => "Модпак",
        _ => "Файл"
    };

    public static string Folder(this CatalogKind kind) => kind switch
    {
        CatalogKind.Mod => "mods",
        CatalogKind.ResourcePack => "resourcepacks",
        CatalogKind.Shader => "shaderpacks",
        _ => ""
    };
}

public sealed class ModrinthProject
{
    public string ProjectId { get; init; } = string.Empty;
    public string Slug { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Author { get; init; } = string.Empty;
    public string? IconUrl { get; init; }
    public List<string> Categories { get; init; } = new();
    public List<string> Versions { get; init; } = new();
    public long Downloads { get; init; }
    public long Follows { get; init; }
    public CatalogKind Kind { get; init; }
    public CatalogSource Source { get; init; } = CatalogSource.Modrinth;
    public string? PageUrl { get; init; }
    public string SlugUrl => $"https://modrinth.com/{Kind.Slug()}/{Slug}";

    [JsonIgnore]
    public string ProjectUrl => !string.IsNullOrWhiteSpace(PageUrl) ? PageUrl! : SlugUrl;

    [JsonIgnore]
    public bool CanInstall => Source switch
    {
        CatalogSource.MinecraftInside => false,
        CatalogSource.CurseForge => Kind != CatalogKind.Modpack,
        _ => true
    };

    [JsonIgnore]
    public string SourceName => Source.Title();

    [JsonIgnore]
    public string DownloadsText => Fmt.Compact(Downloads);

    [JsonIgnore]
    public string LoadersText
    {
        get
        {
            var loaders = Categories
                .Where(c => c is "fabric" or "forge" or "neoforge" or "quilt")
                .Select(c => c switch
                {
                    "fabric" => "Fabric",
                    "forge" => "Forge",
                    "neoforge" => "NeoForge",
                    "quilt" => "Quilt",
                    _ => c
                })
                .Distinct()
                .Take(3)
                .ToList();
            return loaders.Count == 0 ? "Vanilla" : string.Join(" · ", loaders);
        }
    }

    [JsonIgnore]
    public IReadOnlyList<string> TagChips
    {
        get
        {
            var loaderSet = new[] { "fabric", "forge", "neoforge", "quilt" };
            var tags = Categories
                .Where(c => !loaderSet.Contains(c) && !c.Contains('.'))
                .Select(ModrinthCategory.Russian)
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Distinct()
                .Take(2)
                .ToList();
            if (Versions.Count > 0) tags.Add(Versions[^1]);
            return tags;
        }
    }

    [JsonIgnore] public string Initial => string.IsNullOrEmpty(Title) ? "M" : Title[..1].ToUpperInvariant();
    [JsonIgnore] public string InstallButtonLabel => !CanInstall
        ? "Открыть на сайте"
        : Kind == CatalogKind.Modpack ? "Создать сборку" : "Установить";
}

public static class ModrinthCategory
{
    private static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["optimization"] = "Оптимизация",
        ["technology"] = "Технологии",
        ["magic"] = "Магия",
        ["adventure"] = "Приключения",
        ["decoration"] = "Декор",
        ["worldgen"] = "Генерация мира",
        ["library"] = "Библиотека",
        ["utility"] = "Утилиты",
        ["equipment"] = "Снаряжение",
        ["food"] = "Еда",
        ["game-mechanics"] = "Механики",
        ["mobs"] = "Мобы",
        ["storage"] = "Хранилища",
        ["transportation"] = "Транспорт",
        ["redstone"] = "Редстоун",
        ["minigame"] = "Мини-игры",
        ["multiplayer"] = "Мультиплеер",
        ["challenging"] = "Хардкор",
        ["combat"] = "Бой",
        ["building"] = "Строительство",
        ["management"] = "Менеджмент",
        ["social"] = "Социальные",
        ["realistic"] = "Реализм",
        ["fantasy"] = "Фэнтези",
        ["modern"] = "Современные",
        ["medieval"] = "Средневековье",
        ["cartoon"] = "Мультяшные",
        ["simplistic"] = "Минимализм",
        ["themed"] = "Тематические",
        ["tweaks"] = "Твики",
        ["audio"] = "Звук",
        ["blocks"] = "Блоки",
        ["entities"] = "Сущности",
        ["gui"] = "Интерфейс",
        ["fonts"] = "Шрифты",
        ["locale"] = "Локализация",
        ["core"] = "Ядро",
        ["vanilla-like"] = "Ванилла",
        ["semi-realistic"] = "Полуреализм",
        ["photo-realistic"] = "Фотореализм",
        ["pokemon"] = "Покемоны",
        ["16x"] = "16×",
        ["32x"] = "32×",
        ["64x"] = "64×",
        ["128x"] = "128×",
        ["256x"] = "256×",
        ["512x"] = "512×"
    };

    public static string Russian(string value) => Map.TryGetValue(value, out var r) ? r : value;
}

public sealed class ModrinthSearchResult
{
    public long TotalHits { get; init; }
    public int Offset { get; init; }
    public int Limit { get; init; }
    public List<ModrinthProject> Hits { get; init; } = new();
}

public sealed class ModrinthVersionFile
{
    public string VersionId { get; init; } = string.Empty;
    public string ProjectId { get; init; } = string.Empty;
    public string VersionNumber { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public string Url { get; init; } = string.Empty;
    public long Size { get; init; }
    public string? Sha1 { get; init; }
    public string VersionType { get; init; } = "release";
    public List<string> GameVersions { get; init; } = new();
    public List<string> Loaders { get; init; } = new();
    public List<ModrinthDependency> Dependencies { get; init; } = new();
    public string SizeText => Size > 0 ? Fmt.Bytes(Size) : "размер неизвестен";
    public int RequiredDependencies => Dependencies.Count(d => d.DependencyType == "required");
}

public sealed record ModrinthDependency(string? ProjectId, string? VersionId, string DependencyType);

/// <summary>Обязательная зависимость, найденная и разрешённая для конкретной сборки.</summary>
public sealed class ResolvedDependency
{
    public string ProjectId { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string? IconUrl { get; init; }
    public ModrinthVersionFile? File { get; set; }
    public bool AlreadyInstalled { get; set; }
    public string? Problem { get; set; }

    [JsonIgnore] public bool NeedsDownload => File is not null && !AlreadyInstalled;
    [JsonIgnore] public string Initial => string.IsNullOrWhiteSpace(Title) ? "?" : Title.Trim()[..1].ToUpperInvariant();
    [JsonIgnore]
    public string StatusText => AlreadyInstalled
        ? "уже установлена"
        : Problem is not null
            ? Problem
            : File is not null
                ? $"{File.SizeText} · скачается автоматически"
                : "скачается автоматически";
}

public sealed class ModrinthSearchQuery
{
    public string Query { get; init; } = string.Empty;
    public CatalogKind Kind { get; init; }
    public string? GameVersion { get; init; }
    public LoaderKind? Loader { get; init; }
    public string? Category { get; init; }
    public string Sort { get; init; } = "relevance";
    public int Offset { get; init; }
    public int Limit { get; init; } = 20;
}
