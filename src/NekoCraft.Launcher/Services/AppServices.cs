namespace NekoCraft.Launcher.Services;

public sealed class AppServices
{
    public AppPaths Paths { get; } = new();
    public SettingsService Settings { get; }
    public ProfileService Profile { get; }
    public MicrosoftAuthService Microsoft { get; } = new();
    public AccountService Accounts { get; }
    public GitHubService GitHub { get; }
    public NekoIdService NekoId { get; }
    public SkinCatalogService SkinCatalog { get; }
    public InstanceService Instances { get; }
    public ServerService Servers { get; }
    public NewsService News { get; }
    public MinecraftMetaService Meta { get; }
    public DownloadManager Downloads { get; }
    public JavaService Java { get; }
    public ModrinthService Modrinth { get; } = new();
    public CurseForgeService CurseForge { get; }
    public MinecraftInsideService MinecraftInside { get; } = new();
    public ModpackService Modpacks { get; }
    public ServerPingService Ping { get; } = new();
    public ImageCacheService Images { get; }
    public GameConsoleService Console { get; } = new();
    public LaunchService Launch { get; }
    public UIService Ui { get; } = new();
    public LaunchCoordinator Launcher { get; }
    public UpdateService Updates { get; }

    public AppServices()
    {
        Settings = new SettingsService(Paths);
        Updates = new UpdateService(Paths, Settings);
        Accounts = new AccountService(Paths, Settings, Microsoft);
        Profile = new ProfileService(Paths, Settings);
        GitHub = new GitHubService(Paths, Settings);
        NekoId = new NekoIdService(Paths, GitHub, Accounts);
        SkinCatalog = new SkinCatalogService(Paths, Profile, Settings, GitHub, Accounts);
        Instances = new InstanceService(Paths);
        Servers = new ServerService(Paths);
        News = new NewsService(Paths);
        Meta = new MinecraftMetaService(Paths);
        CurseForge = new CurseForgeService(Settings);
        Modpacks = new ModpackService(Paths, Instances, Meta);
        Downloads = new DownloadManager(Settings);
        Java = new JavaService(Paths, Settings);
        Images = new ImageCacheService(Paths);
        Launch = new LaunchService(Paths, Settings, Instances, Meta, Java, Downloads, Console, Accounts);
        Launcher = new LaunchCoordinator(Launch, Instances, Settings, Downloads, Ui);
    }

    public async Task InitializeAsync()
    {
        Paths.Ensure();
        await Settings.LoadAsync();
        await Accounts.LoadAsync();
        await GitHub.LoadAsync();
        await NekoId.LoadAsync();
        NekoId.StartBackgroundSync();
        await Profile.LoadAsync();
        await Instances.LoadAsync();
        await Servers.LoadAsync();
        _ = Task.Run(async () =>
        {
            try { await Java.DetectAsync(); }
            catch { /* Java найдётся позже при запуске */ }
        });
    }
}
