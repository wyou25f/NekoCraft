using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

/// <summary>Поиск модов, ресурспаков, шейдеров и модпаков на minecraft-inside.ru.</summary>
public sealed class MinecraftInsideService
{
    private const string BaseUrl = "https://minecraft-inside.ru";
    private const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36";

    private static readonly Regex CardAnchor = new(
        "<div class=\"box[^\"]*\\bpost\\b[^\"]*\">",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex TitleLink = new(
        "<h2 class=\"box__title\">\\s*<a href=\"([^\"]+)\"[^>]*>(.*?)</a>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);

    private static readonly Regex CoverImage = new(
        "<a href=\"[^\"]*\" class=\"post__cover\"><img[^>]*src=\"([^\"]+)\"",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex AuthorLink = new(
        "<a href=\"/creator/[^\"]+\"[^>]*>([^<]+)</a>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex Description = new(
        "<div style=\"text-align: center\">.*?<br\\s*/?>\\s*(.*?)\\s*</div>",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Singleline);

    private static readonly Regex LoaderIcon = new(
        "class=\"icon icon_([a-z0-9_-]+)\"",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex Views = new(
        "class=\"info__item post__views\" title=\"[^\"]*?(\\d[\\d\\s\\u00a0]*)\"",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex Brackets = new(@"\s*\[[^\]]+\]", RegexOptions.Compiled);
    private static readonly Regex BracketedVersions = new(@"\[([^\]]+)\]", RegexOptions.Compiled);
    private static readonly Regex Tags = new("<[^>]+>", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);

    public async Task<ModrinthSearchResult> SearchAsync(ModrinthSearchQuery query, CancellationToken ct = default)
    {
        var text = query.Query.Trim();
        var page = query.Offset / Math.Max(1, query.Limit) + 1;

        string url;
        if (text.Length > 0)
        {
            // Поиск сайта отдаёт результаты только первой страницей.
            if (page > 1) return new ModrinthSearchResult { Offset = query.Offset, Limit = query.Limit, TotalHits = query.Offset };
            url = $"{BaseUrl}/search/?q={Uri.EscapeDataString(text)}";
        }
        else
        {
            var section = Section(query.Kind);
            url = page <= 1 ? $"{BaseUrl}{section}" : $"{BaseUrl}{section.TrimEnd('/')}/page/{page}/";
        }

        string html;
        var status = 0;
        try
        {
            (status, html) = await FetchCurlAsync(url, ct);
            if (status == 0) (status, html) = await FetchHttpAsync(url, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException("Не удалось связаться с Minecraft Inside. Проверьте интернет и повторите попытку.", ex);
        }
        if (status is < 200 or >= 300)
            throw new InvalidOperationException($"Minecraft Inside ответил ошибкой {status}.");

        var items = ParseCards(html, query.Kind);
        var hasNext = nextPageExists(html);
        var total = query.Offset + items.Count + (hasNext ? Math.Max(query.Limit, 1) : 0);
        return new ModrinthSearchResult
        {
            Offset = query.Offset,
            Limit = query.Limit,
            TotalHits = total,
            Hits = items
        };
    }

    /// <summary>Сайт за Cloudflare отдаёт 403 обычному .NET-клиенту, поэтому сначала пробуем системный curl.exe с браузерными заголовками.</summary>
    private static async Task<(int Status, string Html)> FetchCurlAsync(string url, CancellationToken ct)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "curl.exe",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8
        };
        foreach (var arg in new[]
                 {
                     "-s", "-L", "--compressed", "--max-time", "30",
                     "-A", UserAgent,
                     "-H", "Accept: text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8",
                     "-H", "Accept-Language: ru-RU,ru;q=0.9,en;q=0.8",
                     "--write-out", "\n__NEKO_HTTP__%{http_code}",
                     url
                 })
            psi.ArgumentList.Add(arg);

        using var process = new Process { StartInfo = psi };
        try
        {
            if (!process.Start()) return (0, string.Empty);
        }
        catch
        {
            return (0, string.Empty); // curl.exe недоступен — сработает HttpClient
        }

        using var reg = ct.Register(() => { try { if (!process.HasExited) process.Kill(true); } catch { /* ignored */ } });
        var stdoutTask = process.StandardOutput.ReadToEndAsync(ct);
        var stderrTask = process.StandardError.ReadToEndAsync(ct);
        try
        {
            await process.WaitForExitAsync(ct);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        var text = await stdoutTask;
        _ = await stderrTask;
        if (process.ExitCode != 0 && string.IsNullOrEmpty(text)) return (0, string.Empty);
        const string marker = "\n__NEKO_HTTP__";
        var idx = text.LastIndexOf(marker, StringComparison.Ordinal);
        if (idx < 0) return (0, string.Empty);
        var code = int.TryParse(text[(idx + marker.Length)..].Trim(), out var parsed) ? parsed : 0;
        return (code, text[..idx]);
    }

    private static async Task<(int Status, string Html)> FetchHttpAsync(string url, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd(UserAgent);
        request.Headers.Accept.ParseAdd("text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
        request.Headers.AcceptLanguage.ParseAdd("ru-RU,ru;q=0.9,en;q=0.8");
        using var response = await Net.Client.SendAsync(request, ct);
        var html = await response.Content.ReadAsStringAsync(ct);
        return ((int)response.StatusCode, html);
    }

    private static string Section(CatalogKind kind) => kind switch
    {
        CatalogKind.Mod => "/mods/",
        CatalogKind.ResourcePack => "/resource-packs/",
        CatalogKind.Shader => "/shaders/",
        CatalogKind.Modpack => "/modpacks/",
        _ => "/mods/"
    };

    private static bool nextPageExists(string html)
        => html.Contains("/page/", StringComparison.OrdinalIgnoreCase) &&
           Regex.IsMatch(html, "href=\"[^\"]*/page/\\d+/[^\"]*\"[^>]*>\\s*(?:&raquo;|»|След|Далее)", RegexOptions.IgnoreCase);

    private static List<ModrinthProject> ParseCards(string html, CatalogKind kind)
    {
        var result = new List<ModrinthProject>();
        var anchors = CardAnchor.Matches(html);
        var section = Section(kind);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < anchors.Count; i++)
        {
            var start = anchors[i].Index;
            var end = i + 1 < anchors.Count ? anchors[i + 1].Index : html.Length;
            var block = html.Substring(start, end - start);

            var titleMatch = TitleLink.Match(block);
            if (!titleMatch.Success) continue;

            var href = WebUtility.HtmlDecode(titleMatch.Groups[1].Value.Trim());
            // В поиске попадаются карточки других разделов — оставляем только нужный.
            if (!href.StartsWith(section, StringComparison.OrdinalIgnoreCase)) continue;

            var rawTitle = CleanText(titleMatch.Groups[2].Value);
            if (rawTitle.Length == 0) continue;

            var itemUrl = href.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? href : BaseUrl + href;
            if (!seen.Add(itemUrl)) continue;

            var versions = BracketedVersions.Matches(rawTitle)
                .Select(m => m.Groups[1].Value.Trim())
                .Where(v => v.Length > 0)
                .ToList();
            var title = Spaces.Replace(Brackets.Replace(rawTitle, string.Empty), " ").Trim();
            if (title.Length == 0) title = rawTitle;

            var authorMatch = AuthorLink.Match(block);
            var author = authorMatch.Success ? CleanText(authorMatch.Groups[1].Value) : "Minecraft Inside";

            var imageMatch = CoverImage.Match(block);
            var icon = imageMatch.Success ? WebUtility.HtmlDecode(imageMatch.Groups[1].Value) : string.Empty;
            if (icon.Length > 0 && icon.StartsWith("/", StringComparison.Ordinal)) icon = BaseUrl + icon;

            var descriptionMatch = Description.Match(block);
            var description = descriptionMatch.Success ? CleanText(descriptionMatch.Groups[1].Value) : string.Empty;
            if (description.Length > 320) description = description[..317].TrimEnd() + "…";

            var categories = new List<string>();
            foreach (Match loader in LoaderIcon.Matches(block))
            {
                var loaderSlug = loader.Groups[1].Value.ToLowerInvariant();
                if (loaderSlug is "forge" or "fabric" or "neoforge" or "quilt" or "optifine" or "iris" && !categories.Contains(loaderSlug))
                    categories.Add(loaderSlug);
            }

            long downloads = 0;
            var views = Views.Match(block);
            if (views.Success)
            {
                var digits = Regex.Replace(views.Groups[1].Value, @"\D", string.Empty);
                long.TryParse(digits, out downloads);
            }

            var slug = Path.GetFileNameWithoutExtension(href.TrimEnd('/'));
            result.Add(new ModrinthProject
            {
                ProjectId = "mi:" + slug,
                Slug = slug,
                Title = title,
                Description = description,
                Author = author,
                IconUrl = icon.Length > 0 ? icon : null,
                Categories = categories,
                Versions = versions,
                Downloads = downloads,
                Kind = kind,
                Source = CatalogSource.MinecraftInside,
                PageUrl = itemUrl
            });
        }

        return result;
    }

    private static string CleanText(string html)
    {
        var text = Regex.Replace(html, "<br\\s*/?>", " ", RegexOptions.IgnoreCase);
        text = Tags.Replace(text, " ");
        text = WebUtility.HtmlDecode(text);
        return Spaces.Replace(text, " ").Trim();
    }
}
