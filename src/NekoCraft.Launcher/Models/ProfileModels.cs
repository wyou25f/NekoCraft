using System.Text.Json.Serialization;

namespace NekoCraft.Launcher.Models;

/// <summary>Локальный слот скина. Файл лежит в %APPDATA%\NekoCraft\skins.</summary>
public sealed class SkinSlot : ObservableObject
{
    private string? _filePath;
    private string _displayName = string.Empty;
    private bool _isSlim;
    private string _source = "Импорт";
    private DateTime? _addedUtc;

    public string? FilePath
    {
        get => _filePath;
        set
        {
            if (!Set(ref _filePath, value)) return;
            Raise(nameof(HasSkin), nameof(FileName));
        }
    }

    public string DisplayName
    {
        get => _displayName;
        set => Set(ref _displayName, value);
    }

    public bool IsSlim
    {
        get => _isSlim;
        set { if (Set(ref _isSlim, value)) Raise(nameof(ModelText)); }
    }

    public string Source
    {
        get => _source;
        set => Set(ref _source, value);
    }

    public DateTime? AddedUtc
    {
        get => _addedUtc;
        set { if (Set(ref _addedUtc, value)) Raise(nameof(AddedText)); }
    }

    [JsonIgnore] public bool HasSkin => !string.IsNullOrWhiteSpace(FilePath) && File.Exists(FilePath);
    [JsonIgnore] public string FileName => string.IsNullOrWhiteSpace(FilePath) ? string.Empty : Path.GetFileName(FilePath);
    [JsonIgnore] public string ModelText => IsSlim ? "Slim · 3 пикселя" : "Classic · 4 пикселя";
    [JsonIgnore]
    public string AddedText => AddedUtc is { } date
        ? "Добавлен " + date.ToLocalTime().ToString("dd.MM.yyyy")
        : string.Empty;

    public void RaiseFileState()
    {
        Raise(nameof(HasSkin), nameof(FileName));
    }
}

public sealed class ProfileState
{
    public int SchemaVersion { get; set; } = 1;
    /// <summary>Офлайн-ник хранится и в настройках, здесь — снимок для страницы профиля.</summary>
    public string Nickname { get; set; } = "Steve";
    /// <summary>offline или microsoft. Microsoft-вход честно не подключён в этой сборке.</summary>
    public string AccountKind { get; set; } = "offline";
    public int ActiveSlot { get; set; } = 1;
    public List<SkinSlot> Slots { get; set; } = new() { new SkinSlot(), new SkinSlot() };

    /// <summary>Локальный плащ: PNG в %APPDATA%\NekoCraft\capes. В ванильном Minecraft виден только у Microsoft-аккаунта.</summary>
    public string? CapePath { get; set; }
    public string CapeName { get; set; } = string.Empty;
    public string CapeSource { get; set; } = string.Empty;
    public DateTime? CapeAddedUtc { get; set; }

    [JsonIgnore] public bool HasCape => !string.IsNullOrWhiteSpace(CapePath) && File.Exists(CapePath);
    [JsonIgnore]
    public string CapeMetaText => !HasCape
        ? "Плащ не выбран"
        : string.IsNullOrWhiteSpace(CapeSource) ? CapeName : $"{CapeName} · {CapeSource}";
}

public static class ProfileAccounts
{
    public const string Offline = "offline";
    public const string Microsoft = "microsoft";
}
