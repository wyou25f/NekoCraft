using System.Security;
using System.Text;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

public sealed class SettingsService
{
    private readonly AppPaths _paths;
    private readonly SemaphoreSlim _saveGate = new(1, 1);
    public AppSettings Current { get; private set; } = new();
    public event EventHandler? Changed;

    public SettingsService(AppPaths paths) => _paths = paths;

    public async Task LoadAsync()
    {
        Current = await JsonFile.ReadAsync<AppSettings>(_paths.SettingsFile) ?? CreateDefault();
        Normalize();
    }

    private AppSettings CreateDefault()
    {
        var name = Environment.UserName;
        return new AppSettings
        {
            Nickname = string.IsNullOrWhiteSpace(name) ? "Steve" : name,
            MemoryMb = 4096,
            JvmArgs = JvmPresets.Balanced.Args,
            JvmPresetId = JvmPresets.Balanced.Id
        };
    }

    public void Normalize()
    {
        if (string.IsNullOrWhiteSpace(Current.Nickname)) Current.Nickname = "Steve";
        Current.MemoryMb = Math.Clamp(Current.MemoryMb, HardwareInfo.MinMemoryMb, HardwareInfo.MaxMemoryMb);
        Current.MaxParallelDownloads = Math.Clamp(Current.MaxParallelDownloads, 1, 16);
        if (!AccentNames.All.Contains(Current.AccentName)) Current.AccentName = AccentNames.Mint;
        if (!MotionLevels.All.Contains(Current.MotionLevel)) Current.MotionLevel = MotionLevels.Full;
        if (string.IsNullOrWhiteSpace(Current.JvmPresetId)) Current.JvmPresetId = JvmPresets.Balanced.Id;
        if (Current.JvmArgs is null) Current.JvmArgs = JvmPresets.DefaultArgs;
        if (Current.WindowWidth < 1100 || Current.WindowWidth > 4000) Current.WindowWidth = 1400;
        if (Current.WindowHeight < 700 || Current.WindowHeight > 3000) Current.WindowHeight = 880;
        Current.MicrosoftClientId = (Current.MicrosoftClientId ?? string.Empty).Trim();
        Current.SkinSourceUrl = (Current.SkinSourceUrl ?? string.Empty).Trim().TrimEnd('/');
        Current.GitHubClientId = (Current.GitHubClientId ?? string.Empty).Trim();
        Current.GitHubRepo = (Current.GitHubRepo ?? string.Empty).Trim().Trim('/');
        Current.CurseForgeApiKey = (Current.CurseForgeApiKey ?? string.Empty).Trim();
        Current.SkinNekoRoot = (Current.SkinNekoRoot ?? string.Empty).Trim().TrimEnd('/');
        if (string.IsNullOrWhiteSpace(Current.SkinNekoRoot)) Current.SkinNekoRoot = Models.SkinNekoDefaults.Root;
        Current.UpdateRepo = (Current.UpdateRepo ?? string.Empty).Trim().Trim('/');
        if (string.IsNullOrWhiteSpace(Current.UpdateRepo)) Current.UpdateRepo = Models.UpdateServiceDefaults.Repo;
    }

    public async Task SaveAsync()
    {
        await _saveGate.WaitAsync();
        try
        {
            Normalize();
            await JsonFile.WriteAsync(_paths.SettingsFile, Current);
            Changed?.Invoke(this, EventArgs.Empty);
        }
        finally
        {
            _saveGate.Release();
        }
    }

    public string SafeNickname()
    {
        var name = (Current.Nickname ?? string.Empty).Trim();
        var sb = new StringBuilder();
        foreach (var c in name)
        {
            if (char.IsLetterOrDigit(c) || c == '_') sb.Append(c);
            if (sb.Length >= 16) break;
        }
        var result = sb.ToString();
        return result.Length >= 3 ? result : "Player" + Random.Shared.Next(100, 999);
    }

    public string EffectiveJvmArgs(GameInstance? instance)
    {
        if (instance is { UseGlobalJvm: false } && instance.JvmArgsOverride is not null)
            return instance.JvmArgsOverride;
        return Current.JvmArgs ?? string.Empty;
    }

    public int EffectiveMemory(GameInstance? instance)
        => instance?.MemoryMb ?? Current.MemoryMb;

    public string? EffectiveJava(GameInstance? instance)
        => !string.IsNullOrWhiteSpace(instance?.JavaPath) ? instance.JavaPath : Current.JavaPath;

    public static string Escape(string value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;
        var sb = new StringBuilder();
        foreach (var c in value)
        {
            if (char.IsControl(c) && c is not '\n' and not '\r' and not '\t') continue;
            sb.Append(c);
        }
        return sb.ToString();
    }
}
