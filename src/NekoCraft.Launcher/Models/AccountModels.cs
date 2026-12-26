using System.Text.Json.Serialization;

namespace NekoCraft.Launcher.Models;

public enum AccountKind
{
    Offline,
    Microsoft
}

/// <summary>Аккаунт лаунчера: офлайн-профиль или Microsoft-аккаунт с токенами Minecraft.</summary>
public sealed class Account
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public AccountKind Kind { get; set; } = AccountKind.Offline;
    public string Name { get; set; } = "Steve";
    public string Uuid { get; set; } = string.Empty;
    public string? AccessToken { get; set; }
    public string? RefreshToken { get; set; }
    public DateTime? ExpiresUtc { get; set; }
    public string? Xuid { get; set; }
    public DateTime? LastUsedUtc { get; set; }

    [JsonIgnore] public bool IsMicrosoft => Kind == AccountKind.Microsoft;
    [JsonIgnore] public bool IsActive { get; set; }
    [JsonIgnore] public string Initial => string.IsNullOrWhiteSpace(Name) ? "?" : Name[..1].ToUpperInvariant();
    [JsonIgnore] public string KindText => IsMicrosoft ? "Microsoft" : "Офлайн";
    [JsonIgnore] public string KindHint => IsMicrosoft ? "вход через Microsoft" : "локальный профиль";
    [JsonIgnore] public string ShortUuid => string.IsNullOrWhiteSpace(Uuid) ? string.Empty : Uuid.Replace("-", string.Empty)[..Math.Min(8, Uuid.Replace("-", string.Empty).Length)];
    [JsonIgnore] public string ServerAccessToken => IsMicrosoft && !string.IsNullOrWhiteSpace(AccessToken) ? AccessToken : "0";
    [JsonIgnore] public string ServerUserType => IsMicrosoft ? "msa" : "legacy";
    [JsonIgnore] public string ServerXuid => IsMicrosoft ? Xuid ?? string.Empty : string.Empty;
    [JsonIgnore]
    public string UuidWithDashes
    {
        get
        {
            var hex = (Uuid ?? string.Empty).Replace("-", string.Empty).ToLowerInvariant();
            if (hex.Length != 32) return Uuid ?? string.Empty;
            return $"{hex[..8]}-{hex[8..12]}-{hex[12..16]}-{hex[16..20]}-{hex[20..]}";
        }
    }
}

public sealed class AccountsState
{
    public int SchemaVersion { get; set; } = 1;
    public string? ActiveId { get; set; }
    public List<Account> Accounts { get; set; } = new();
}

public sealed class MinecraftCape
{
    public string Id { get; set; } = string.Empty;
    public string? State { get; set; }
    public string? Url { get; set; }
    public string? Alias { get; set; }
    [JsonIgnore] public bool IsActive => string.Equals(State, "ACTIVE", StringComparison.OrdinalIgnoreCase);
    [JsonIgnore] public string DisplayName => string.IsNullOrWhiteSpace(Alias) ? Id : Alias!;
}

public sealed class MinecraftProfile
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public List<MinecraftCape> Capes { get; set; } = new();
}
