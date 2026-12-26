using System.Text.Json.Serialization;

namespace NekoCraft.Launcher.Models;

/// <summary>NekoID — единый аккаунт лаунчера: вход по паролю, через GitHub или через Microsoft.</summary>
public sealed class NekoIdAccount
{
    public string Id { get; set; } = string.Empty;
    public string Nick { get; set; } = string.Empty;
    /// <summary>online — ветка SkinNeko для Microsoft-аккаунтов, offline — для офлайн-аккаунтов.</summary>
    public string Mode { get; set; } = "offline";
    public string? PasswordSalt { get; set; }
    public string? PasswordHash { get; set; }
    /// <summary>PBKDF2-SHA256 для облачных записей; null — старый локальный формат лаунчера.</summary>
    public string? PasswordAlg { get; set; }
    public int? PasswordIterations { get; set; }
    public string? GitHubLogin { get; set; }
    public string? MicrosoftUuid { get; set; }
    public string? MicrosoftName { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;

    [JsonIgnore] public bool IsOnline => string.Equals(Mode, "online", StringComparison.OrdinalIgnoreCase);
    [JsonIgnore] public bool HasPassword => !string.IsNullOrEmpty(PasswordHash) && !string.IsNullOrEmpty(PasswordSalt);
    [JsonIgnore] public bool HasGitHub => !string.IsNullOrWhiteSpace(GitHubLogin);
    [JsonIgnore] public bool HasMicrosoft => !string.IsNullOrWhiteSpace(MicrosoftUuid);
    [JsonIgnore] public bool IsActive { get; set; }
    [JsonIgnore] public string Initial => string.IsNullOrWhiteSpace(Id) ? "?" : Id[..1].ToUpperInvariant();
    [JsonIgnore] public string BranchText => IsOnline ? "online" : "offline";
    [JsonIgnore] public string ModeText => IsOnline ? "Онлайн · Microsoft" : "Офлайн · не-Microsoft";
    [JsonIgnore] public string ModeHint => IsOnline ? "ветка online · для online-mode серверов" : "ветка offline · для offline-mode серверов";
    [JsonIgnore] public string NickText => string.IsNullOrWhiteSpace(Nick) ? "не указан" : Nick;
    [JsonIgnore] public string GitHubText => HasGitHub ? GitHubLogin! : "не привязан";
    [JsonIgnore] public string MicrosoftText => HasMicrosoft
        ? (string.IsNullOrWhiteSpace(MicrosoftName) ? MicrosoftUuid! : MicrosoftName!)
        : "не привязан";
    [JsonIgnore] public string MethodsText
    {
        get
        {
            var parts = new List<string>();
            if (HasPassword) parts.Add("пароль");
            if (HasGitHub) parts.Add("GitHub");
            if (HasMicrosoft) parts.Add("Microsoft");
            return parts.Count == 0 ? "нет способов входа" : string.Join(" · ", parts);
        }
    }
}

public sealed class NekoIdState
{
    public int SchemaVersion { get; set; } = 1;
    public string? ActiveId { get; set; }
    public List<NekoIdAccount> Accounts { get; set; } = new();
}

/// <summary>Токен доступа к приватному репозиторию wyou25f/NekoID (fine-grained PAT).</summary>
public sealed class NekoIdCloudToken
{
    public string Token { get; set; } = string.Empty;
    public DateTime SavedUtc { get; set; } = DateTime.UtcNow;
}
