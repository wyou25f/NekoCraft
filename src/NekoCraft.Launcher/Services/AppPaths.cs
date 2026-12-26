namespace NekoCraft.Launcher.Services;

/// <summary>Все пути лаунчера живут в %APPDATA%\NekoCraft, кэш — в %LOCALAPPDATA%\NekoCraft.</summary>
public sealed class AppPaths
{
    public string Root { get; private set; } = string.Empty;
    public string InstancesRoot { get; private set; } = string.Empty;
    public string MetaRoot { get; private set; } = string.Empty;
    public string VersionsRoot { get; private set; } = string.Empty;
    public string LibrariesRoot { get; private set; } = string.Empty;
    public string AssetsRoot { get; private set; } = string.Empty;
    public string NativesRoot { get; private set; } = string.Empty;
    public string InstallersRoot { get; private set; } = string.Empty;
    public string JavaRoot { get; private set; } = string.Empty;
    public string CacheRoot { get; private set; } = string.Empty;
    public string ImageCacheRoot { get; private set; } = string.Empty;
    public string LogsRoot { get; private set; } = string.Empty;
    public string SkinsRoot { get; private set; } = string.Empty;
    public string CapesRoot { get; private set; } = string.Empty;
    public string SettingsFile { get; private set; } = string.Empty;
    public string InstancesFile { get; private set; } = string.Empty;
    public string ServersFile { get; private set; } = string.Empty;
    public string NewsCacheFile { get; private set; } = string.Empty;
    public string ProfileFile { get; private set; } = string.Empty;
    public string AccountsFile { get; private set; } = string.Empty;
    public string GitHubFile { get; private set; } = string.Empty;
    public string NekoIdFile { get; private set; } = string.Empty;
    public string NekoIdCloudFile { get; private set; } = string.Empty;
    public string CatalogCacheFile { get; private set; } = string.Empty;
    public string UpdatesRoot { get; private set; } = string.Empty;

    public void Ensure()
    {
        Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NekoCraft");
        CacheRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NekoCraft", "cache");
        InstancesRoot = Path.Combine(Root, "instances");
        MetaRoot = Path.Combine(Root, "meta");
        VersionsRoot = Path.Combine(MetaRoot, "versions");
        LibrariesRoot = Path.Combine(MetaRoot, "libraries");
        AssetsRoot = Path.Combine(MetaRoot, "assets");
        NativesRoot = Path.Combine(MetaRoot, "natives");
        InstallersRoot = Path.Combine(MetaRoot, "installers");
        JavaRoot = Path.Combine(Root, "java");
        ImageCacheRoot = Path.Combine(CacheRoot, "images");
        LogsRoot = Path.Combine(Root, "logs");
        SkinsRoot = Path.Combine(Root, "skins");
        CapesRoot = Path.Combine(Root, "capes");
        SettingsFile = Path.Combine(Root, "settings.json");
        InstancesFile = Path.Combine(Root, "instances.json");
        ServersFile = Path.Combine(Root, "servers.json");
        NewsCacheFile = Path.Combine(CacheRoot, "news.json");
        ProfileFile = Path.Combine(Root, "profile.json");
        AccountsFile = Path.Combine(Root, "accounts.json");
        GitHubFile = Path.Combine(Root, "github.json");
        NekoIdFile = Path.Combine(Root, "neko-id.json");
        NekoIdCloudFile = Path.Combine(Root, "neko-id-cloud.json");
        CatalogCacheFile = Path.Combine(CacheRoot, "skins-catalog.json");
        UpdatesRoot = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NekoCraft", "updates");

        foreach (var dir in new[]
                 {
                     Root, CacheRoot, InstancesRoot, MetaRoot, VersionsRoot, LibrariesRoot, AssetsRoot,
                     NativesRoot, InstallersRoot, JavaRoot, ImageCacheRoot, LogsRoot, SkinsRoot, CapesRoot, UpdatesRoot
                 })
        {
            Directory.CreateDirectory(dir);
        }
    }

    public string InstanceDirectory(string directoryName) => Path.Combine(InstancesRoot, directoryName);

    public string SafeJoin(string root, string relative)
    {
        var rootFull = Path.GetFullPath(root);
        var rootPrefix = rootFull.EndsWith(Path.DirectorySeparatorChar) ? rootFull : rootFull + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(rootFull, relative));
        if (!full.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(full, rootFull, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Недопустимый путь.");
        return full;
    }
}
