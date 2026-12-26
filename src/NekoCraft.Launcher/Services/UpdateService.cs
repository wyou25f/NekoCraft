using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

public sealed class UpdateCheckException : Exception
{
    public UpdateCheckException(string message, Exception? inner = null) : base(message, inner) { }
}

public sealed record UpdateInfo(
    string Version,
    string Tag,
    string Title,
    string Notes,
    string PageUrl,
    string? AssetName,
    string? AssetUrl,
    long AssetSize,
    DateTime? PublishedUtc);

/// <summary>Проверка и установка обновлений лаунчера через GitHub Releases.</summary>
public sealed class UpdateService
{
    public const string DefaultRepo = "wyou25f/NekoCraft";

    private readonly AppPaths _paths;
    private readonly SettingsService _settings;

    public UpdateService(AppPaths paths, SettingsService settings)
    {
        _paths = paths;
        _settings = settings;
    }

    public static string CurrentVersion
    {
        get
        {
            var version = Assembly.GetExecutingAssembly().GetName().Version;
            return version is null ? "0.1.0" : $"{version.Major}.{version.Minor}.{Math.Max(0, version.Build)}";
        }
    }

    public string Repo
    {
        get
        {
            var repo = (_settings.Current.UpdateRepo ?? string.Empty).Trim().Trim('/');
            return repo.Length >= 3 && repo.Contains('/') ? repo : DefaultRepo;
        }
    }

    public string RepoUrl => $"https://github.com/{Repo}";

    public async Task<UpdateInfo?> CheckAsync(CancellationToken ct = default, bool includePrerelease = false)
    {
        var url = $"https://api.github.com/repos/{Repo}/releases?per_page=15";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        request.Headers.UserAgent.ParseAdd("NekoCraft-Launcher/" + CurrentVersion);

        HttpResponseMessage response;
        try
        {
            response = await Net.Client.SendAsync(request, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new UpdateCheckException("Не удалось связаться с GitHub. Проверьте интернет и повторите попытку.", ex);
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.NotFound)
                throw new UpdateCheckException($"Репозиторий обновлений {Repo} не найден. Укажите свой репозиторий с релизами в настройках.");
            if (response.StatusCode == HttpStatusCode.Forbidden || response.StatusCode == (HttpStatusCode)429)
                throw new UpdateCheckException("GitHub временно ограничил число запросов. Попробуйте позже.");
            if (!response.IsSuccessStatusCode)
                throw new UpdateCheckException($"GitHub ответил ошибкой {(int)response.StatusCode}. Попробуйте позже.");

            var body = await response.Content.ReadAsStringAsync(ct);
            JsonNode? root;
            try { root = JsonNode.Parse(body); }
            catch (JsonException) { throw new UpdateCheckException("GitHub вернул неожиданный ответ."); }
            if (root is not JsonArray releases)
                throw new UpdateCheckException("GitHub вернул неожиданный ответ.");

            var current = ParseVersion(CurrentVersion) ?? (0, 0, 0);
            foreach (var node in releases)
            {
                if (node is not JsonObject release) continue;
                if (GetBool(release, "draft")) continue;
                if (!includePrerelease && GetBool(release, "prerelease")) continue;

                var tag = GetString(release, "tag_name") ?? GetString(release, "name") ?? string.Empty;
                var version = ParseVersion(tag);
                if (version is null || Compare(version.Value, current) <= 0) continue;

                var assets = release["assets"] as JsonArray;
                string? assetName = null, assetUrl = null;
                long assetSize = 0;
                if (assets is not null)
                {
                    string? fallbackName = null, fallbackUrl = null;
                    long fallbackSize = 0;
                    foreach (var assetNode in assets)
                    {
                        if (assetNode is not JsonObject asset) continue;
                        var assetFileName = GetString(asset, "name") ?? string.Empty;
                        var download = GetString(asset, "browser_download_url");
                        if (string.IsNullOrWhiteSpace(download)) continue;
                        var size = GetLong(asset, "size");
                        var lower = assetFileName.ToLowerInvariant();
                        if (lower.EndsWith(".zip") && (lower.Contains("win") || lower.Contains("neko")))
                        {
                            assetName = assetFileName; assetUrl = download; assetSize = size;
                            break;
                        }
                        if (lower.EndsWith(".exe") && fallbackUrl is null)
                        {
                            fallbackName = assetFileName; fallbackUrl = download; fallbackSize = size;
                        }
                    }
                    assetName ??= fallbackName;
                    assetUrl ??= fallbackUrl;
                    assetSize = assetUrl == fallbackUrl && fallbackUrl is not null ? fallbackSize : assetSize;
                }

                DateTime? published = DateTime.TryParse(GetString(release, "published_at"), out var parsed)
                    ? parsed.ToUniversalTime()
                    : null;

                return new UpdateInfo(
                    Version: $"{version.Value.Major}.{version.Value.Minor}.{version.Value.Build}",
                    Tag: tag,
                    Title: GetString(release, "name") is { Length: > 0 } name ? name : $"NekoCraft {tag}",
                    Notes: GetString(release, "body") ?? string.Empty,
                    PageUrl: GetString(release, "html_url") ?? RepoUrl + "/releases",
                    AssetName: assetName,
                    AssetUrl: assetUrl,
                    AssetSize: assetSize,
                    PublishedUtc: published);
            }
        }
        return null;
    }

    /// <summary>Скачивает архив или exe обновления в %LOCALAPPDATA%\NekoCraft\updates.</summary>
    public async Task<string> DownloadAsync(UpdateInfo info, DownloadContext ctx)
    {
        if (string.IsNullOrWhiteSpace(info.AssetUrl))
            throw new UpdateCheckException("В последнем релизе нет файла обновления (нужен .zip или .exe).");
        var fileName = Path.GetFileName(info.AssetName ?? "NekoCraft-update.zip");
        foreach (var c in Path.GetInvalidFileNameChars()) fileName = fileName.Replace(c, '_');
        var destination = Path.Combine(_paths.UpdatesRoot, fileName);
        var request = new DownloadRequest(info.AssetUrl, destination, info.AssetSize > 0 ? info.AssetSize : null);
        await ctx.DownloadManyAsync(new[] { request });
        return destination;
    }

    /// <summary>Запускает отдельный скрипт, который дождётся выхода лаунчера, заменит файлы и перезапустит его.</summary>
    public void ApplyAndRestart(string archivePath)
    {
        var launcher = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(launcher) || !File.Exists(launcher))
            throw new UpdateCheckException("Не удалось определить путь к лаунчеру для перезапуска.");
        var installDir = Path.GetDirectoryName(launcher) ?? AppContext.BaseDirectory;
        Directory.CreateDirectory(_paths.UpdatesRoot);

        var script = Path.Combine(_paths.UpdatesRoot, "apply-update.ps1");
        var scriptText = """
            param(
                [int]$ProcessId,
                [string]$Archive,
                [string]$InstallDir,
                [string]$Launcher
            )
            $ErrorActionPreference = 'SilentlyContinue'
            $log = Join-Path (Split-Path $Archive -Parent) 'apply-update.log'
            "start $(Get-Date -Format o)" | Out-File -LiteralPath $log -Encoding utf8
            try { Wait-Process -Id $ProcessId -Timeout 45 } catch { }
            Start-Sleep -Milliseconds 800
            try {
                if ($Archive.ToLowerInvariant().EndsWith('.zip')) {
                    $temp = Join-Path (Split-Path $Archive -Parent) ('unpack-' + [Guid]::NewGuid().ToString('N'))
                    Expand-Archive -LiteralPath $Archive -DestinationPath $temp -Force
                    $found = Get-ChildItem -LiteralPath $temp -Filter 'NekoCraft.exe' -Recurse -File | Select-Object -First 1
                    if ($found) {
                        $sourceDir = $found.DirectoryName
                        Get-ChildItem -LiteralPath $sourceDir -Force | ForEach-Object {
                            Copy-Item -LiteralPath $_.FullName -Destination $InstallDir -Recurse -Force
                        }
                    } else {
                        Get-ChildItem -LiteralPath $temp -Force | ForEach-Object {
                            Copy-Item -LiteralPath $_.FullName -Destination $InstallDir -Recurse -Force
                        }
                    }
                    Remove-Item -LiteralPath $temp -Recurse -Force
                } else {
                    Copy-Item -LiteralPath $Archive -Destination $Launcher -Force
                }
                "applied $(Get-Date -Format o)" | Out-File -LiteralPath $log -Append -Encoding utf8
                Start-Process -FilePath $Launcher -WorkingDirectory $InstallDir
                "restarted $(Get-Date -Format o)" | Out-File -LiteralPath $log -Append -Encoding utf8
            } catch {
                "ERROR $($_.Exception.Message)" | Out-File -LiteralPath $log -Append -Encoding utf8
            }
            Remove-Item -LiteralPath $PSCommandPath -Force
            """;
        File.WriteAllText(script, scriptText, new UTF8Encoding(false));

        var arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{script}\" " +
                        $"-ProcessId {Environment.ProcessId} -Archive \"{archivePath}\" -InstallDir \"{installDir}\" -Launcher \"{launcher}\"";
        Process.Start(new ProcessStartInfo("powershell.exe", arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = _paths.UpdatesRoot
        });
    }

    private static (int Major, int Minor, int Build)? ParseVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var text = value.Trim().TrimStart('v', 'V');
        var plus = text.IndexOfAny(new[] { '-', '+', ' ' });
        if (plus >= 0) text = text[..plus];
        var parts = text.Split('.');
        if (parts.Length == 0 || !int.TryParse(parts[0], out var major)) return null;
        int.TryParse(parts.Length > 1 ? parts[1] : "0", out var minor);
        int.TryParse(parts.Length > 2 ? parts[2] : "0", out var build);
        return (major, minor, build);
    }

    private static int Compare((int Major, int Minor, int Build) a, (int Major, int Minor, int Build) b)
    {
        var c = a.Major.CompareTo(b.Major);
        if (c != 0) return c;
        c = a.Minor.CompareTo(b.Minor);
        return c != 0 ? c : a.Build.CompareTo(b.Build);
    }

    private static string? GetString(JsonObject obj, string name)
        => obj[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static bool GetBool(JsonObject obj, string name)
        => obj[name] is JsonValue value && value.TryGetValue<bool>(out var flag) && flag;

    private static long GetLong(JsonObject obj, string name)
        => obj[name] is JsonValue value && value.TryGetValue<long>(out var number) ? number : 0;
}
