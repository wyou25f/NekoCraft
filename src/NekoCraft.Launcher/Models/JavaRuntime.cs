namespace NekoCraft.Launcher.Models;

public sealed class JavaRuntime
{
    public string Path { get; init; } = string.Empty;
    public int MajorVersion { get; init; }
    public string VersionString { get; init; } = string.Empty;
    public string Vendor { get; init; } = string.Empty;
    public string Architecture { get; init; } = string.Empty;
    public bool IsCustom { get; init; }
    public string Directory => System.IO.Path.GetDirectoryName(Path) ?? Path;
    public string DisplayName => $"Java {MajorVersion}" + (string.IsNullOrWhiteSpace(Vendor) ? "" : $" · {Vendor}");
    public string BitText => Architecture.Contains("64") ? "64-бит" : Architecture;
    public string ShortPath => Directory.Length > 46 ? "…" + Directory[^45..] : Directory;
}
