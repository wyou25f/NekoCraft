using System.Text.Json.Serialization;
using System.Windows.Media.Imaging;

namespace NekoCraft.Launcher.Models;

/// <summary>Статический каталог скинов и плащей (catalog.json на GitHub Pages или любом хостинге).</summary>
public sealed class SkinCatalog
{
    public int Schema { get; set; } = 1;
    public string Name { get; set; } = "NekoCraft Skins";
    public string Description { get; set; } = string.Empty;
    public List<SkinCatalogSkin> Skins { get; set; } = new();
    public List<SkinCatalogCape> Capes { get; set; } = new();
}

public sealed class SkinCatalogSkin : ObservableObject
{
    private BitmapSource? _preview;

    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string File { get; set; } = string.Empty;
    public string Model { get; set; } = "classic";
    public List<string> Tags { get; set; } = new();
    public int Downloads { get; set; }

    [JsonIgnore] public string Url { get; set; } = string.Empty;
    [JsonIgnore] public bool IsSlim => string.Equals(Model, "slim", StringComparison.OrdinalIgnoreCase);
    [JsonIgnore] public string ModelText => IsSlim ? "Slim" : "Classic";
    [JsonIgnore] public string TagsText => Tags.Count == 0 ? string.Empty : string.Join(" · ", Tags);
    [JsonIgnore] public string Subtitle => string.IsNullOrWhiteSpace(Author) ? ModelText : $"{Author} · {ModelText}";
    [JsonIgnore] public string Initial => string.IsNullOrWhiteSpace(Name) ? "?" : Name.Trim()[..1].ToUpperInvariant();
    [JsonIgnore] public string DownloadsText => Downloads > 0 ? $"{Downloads} установок" : "Новинка";
    [JsonIgnore]
    public BitmapSource? Preview
    {
        get => _preview;
        set { if (Set(ref _preview, value)) OnPropertyChanged(nameof(HasPreview)); }
    }
    [JsonIgnore] public bool HasPreview => _preview is not null;
}

public sealed class SkinCatalogCape : ObservableObject
{
    private BitmapSource? _preview;

    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Author { get; set; } = string.Empty;
    public string File { get; set; } = string.Empty;
    public List<string> Tags { get; set; } = new();
    public int Downloads { get; set; }

    [JsonIgnore] public string Url { get; set; } = string.Empty;
    [JsonIgnore] public string TagsText => Tags.Count == 0 ? string.Empty : string.Join(" · ", Tags);
    [JsonIgnore] public string Subtitle => string.IsNullOrWhiteSpace(Author) ? "Плащ" : Author;
    [JsonIgnore] public string Initial => string.IsNullOrWhiteSpace(Name) ? "?" : Name.Trim()[..1].ToUpperInvariant();
    [JsonIgnore] public string DownloadsText => Downloads > 0 ? $"{Downloads} установок" : "Новинка";
    [JsonIgnore]
    public BitmapSource? Preview
    {
        get => _preview;
        set { if (Set(ref _preview, value)) OnPropertyChanged(nameof(HasPreview)); }
    }
    [JsonIgnore] public bool HasPreview => _preview is not null;
}

public sealed class GitHubDeviceCode
{
    [JsonPropertyName("device_code")] public string DeviceCode { get; set; } = string.Empty;
    [JsonPropertyName("user_code")] public string UserCode { get; set; } = string.Empty;
    [JsonPropertyName("verification_uri")] public string VerificationUri { get; set; } = string.Empty;
    [JsonPropertyName("expires_in")] public int ExpiresInSeconds { get; set; }
    [JsonPropertyName("interval")] public int IntervalSeconds { get; set; } = 5;
}

public sealed class GitHubSession
{
    public string AccessToken { get; set; } = string.Empty;
    public string Login { get; set; } = string.Empty;
    public string? AvatarUrl { get; set; }
    public DateTime SavedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class GitHubUser
{
    public string Login { get; set; } = string.Empty;
    [JsonPropertyName("avatar_url")] public string? AvatarUrl { get; set; }
}
