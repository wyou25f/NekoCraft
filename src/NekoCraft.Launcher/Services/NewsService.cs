using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

public sealed class NewsService
{
    private readonly AppPaths _paths;
    private const string NewsUrl = "https://launchercontent.mojang.com/v2/news.json";
    private const string CommunityRssUrl = "https://www.minecraft.net/en-us/feeds/community-content/rss";
    private const string ImageRoot = "https://launchercontent.mojang.com";
    private const int MaxItems = 14;

    public NewsService(AppPaths paths) => _paths = paths;

    public async Task<IReadOnlyList<NewsItem>> GetNewsAsync(bool force = false, CancellationToken ct = default)
    {
        var cacheInfo = new FileInfo(_paths.NewsCacheFile);
        var cacheAge = cacheInfo.Exists ? DateTime.UtcNow - cacheInfo.LastWriteTimeUtc : TimeSpan.MaxValue;

        if (!force && cacheInfo.Exists)
        {
            try
            {
                var cached = JsonSerializer.Deserialize<List<NewsItem>>(
                    await File.ReadAllTextAsync(_paths.NewsCacheFile, ct), JsonFile.Options);
                if (cached is { Count: > 0 })
                {
                    // Старый кэш без обложек перезапрашиваем быстрее, чтобы картинки появились.
                    var hasAnyImage = cached.Any(n => !string.IsNullOrWhiteSpace(n.ImageUrl));
                    var ttl = hasAnyImage ? TimeSpan.FromHours(1) : TimeSpan.FromMinutes(5);
                    if (cacheAge < ttl) return cached;
                }
            }
            catch { /* пересоберём заново */ }
        }

        var fresh = await FetchAllAsync(ct);
        if (fresh.Count > 0)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_paths.NewsCacheFile)!);
                await File.WriteAllTextAsync(_paths.NewsCacheFile, JsonSerializer.Serialize(fresh, JsonFile.Options), ct);
            }
            catch { /* кэш не критичен */ }
            return fresh;
        }

        // Сеть недоступна — пробуем старый кэш, затем локальные советы.
        try
        {
            if (cacheInfo.Exists)
            {
                var cached = JsonSerializer.Deserialize<List<NewsItem>>(
                    await File.ReadAllTextAsync(_paths.NewsCacheFile, ct), JsonFile.Options);
                if (cached is { Count: > 0 }) return cached;
            }
        }
        catch { /* fallback */ }
        return Fallback();
    }

    private static async Task<List<NewsItem>> FetchAllAsync(CancellationToken ct)
    {
        var all = new List<NewsItem>();
        var jsonTask = FetchMojangJsonAsync(ct);
        var rssTask = FetchCommunityRssAsync(ct);
        try { await Task.WhenAll(jsonTask, rssTask); } catch { /* разберём то, что успело загрузиться */ }

        try { if (jsonTask.IsCompletedSuccessfully) all.AddRange(await jsonTask); } catch { /* источник недоступен */ }
        try { if (rssTask.IsCompletedSuccessfully) all.AddRange(await rssTask); } catch { /* источник недоступен */ }

        return all
            .GroupBy(n => n.Title, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(n => n.Date).First())
            .OrderByDescending(n => n.Date)
            .Take(MaxItems)
            .ToList();
    }

    private static async Task<List<NewsItem>> FetchMojangJsonAsync(CancellationToken ct)
    {
        var json = await Net.GetStringAsync(NewsUrl, TimeSpan.FromSeconds(20), ct);
        return Parse(json);
    }

    private static async Task<List<NewsItem>> FetchCommunityRssAsync(CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, CommunityRssUrl);
        request.Headers.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) NekoCraft/0.1");
        request.Headers.Accept.ParseAdd("application/rss+xml, application/xml;q=0.9, */*;q=0.5");
        using var response = await Net.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        var xml = await response.Content.ReadAsStringAsync(ct);
        return ParseRss(xml);
    }

    private static List<NewsItem> Parse(string json)
    {
        var list = new List<NewsItem>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("entries", out var entries)) return list;
            foreach (var entry in entries.EnumerateArray())
            {
                var title = GetString(entry, "title");
                if (string.IsNullOrWhiteSpace(title)) continue;
                var category = GetString(entry, "category");
                var tag = GetString(entry, "tag");
                var text = GetString(entry, "text");
                var link = GetString(entry, "readMoreLink");
                var image = string.Empty;
                if (entry.TryGetProperty("newsPageImage", out var newsImage))
                    image = GetString(newsImage, "url");
                if (string.IsNullOrWhiteSpace(image) && entry.TryGetProperty("playPageImage", out var playImage))
                    image = GetString(playImage, "url");
                if (string.IsNullOrWhiteSpace(image) && entry.TryGetProperty("image", out var simpleImage))
                    image = GetString(simpleImage, "url");
                if (!string.IsNullOrWhiteSpace(image) && image.StartsWith('/')) image = ImageRoot + image;

                var date = DateTime.Today;
                DateTime.TryParse(GetString(entry, "date"), out date);
                var types = new List<string>();
                if (entry.TryGetProperty("newsType", out var typesEl) && typesEl.ValueKind == JsonValueKind.Array)
                    types.AddRange(typesEl.EnumerateArray().Select(t => t.GetString() ?? "").Where(t => t.Length > 0));
                if (types.Count > 0 && !types.Contains("Java")) continue;

                list.Add(new NewsItem
                {
                    Id = GetString(entry, "id") is { Length: > 0 } id ? id : Guid.NewGuid().ToString("N"),
                    Title = title.Trim(),
                    Summary = Fmt.WithoutCodes(text),
                    Category = string.IsNullOrWhiteSpace(category) ? "Minecraft" : category,
                    Tag = string.IsNullOrWhiteSpace(tag) ? "news" : tag,
                    Date = date,
                    ImageUrl = string.IsNullOrWhiteSpace(image) ? null : image,
                    ReadMoreUrl = string.IsNullOrWhiteSpace(link) ? "https://www.minecraft.net/" : link,
                    Source = "Minecraft.net",
                    IsFallback = false
                });
            }
        }
        catch
        {
            return new List<NewsItem>();
        }

        return list.OrderByDescending(n => n.Date).Take(MaxItems).ToList();
    }

    private static List<NewsItem> ParseRss(string xml)
    {
        var list = new List<NewsItem>();
        try
        {
            var doc = XDocument.Parse(xml);
            foreach (var item in doc.Descendants("item"))
            {
                var title = CleanText(item.Element("title")?.Value ?? string.Empty);
                if (title.Length == 0) continue;
                var link = (item.Element("link")?.Value ?? string.Empty).Trim();
                var categories = item.Elements("category").Select(c => c.Value.Trim()).Where(c => c.Length > 0).ToList();
                var descriptionRaw = item.Element("description")?.Value ?? string.Empty;
                var summary = CleanText(descriptionRaw);
                if (summary.Length > 320) summary = summary[..317].TrimEnd() + "…";

                var image = item.Elements().FirstOrDefault(e => e.Name.LocalName is "enclosure" &&
                                                                (string?)e.Attribute("type") is { } t &&
                                                                t.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                    ?.Attribute("url")?.Value;
                image ??= item.Elements().FirstOrDefault(e => e.Name.LocalName == "content" || e.Name.LocalName == "thumbnail")
                    ?.Attribute("url")?.Value;
                if (string.IsNullOrWhiteSpace(image))
                {
                    // media:group/media:content или media:thumbnail внутри вложенных элементов.
                    image = item.Descendants()
                        .Where(e => e.Name.LocalName is "content" or "thumbnail")
                        .Select(e => (string?)e.Attribute("url"))
                        .FirstOrDefault(u => !string.IsNullOrWhiteSpace(u) &&
                                             (u.StartsWith("http", StringComparison.OrdinalIgnoreCase) || u.StartsWith("//", StringComparison.Ordinal)));
                }
                image ??= ExtractFirstImage(descriptionRaw);
                if (!string.IsNullOrWhiteSpace(image) && image.StartsWith("//", StringComparison.Ordinal)) image = "https:" + image;

                var date = DateTime.Today;
                var pubDate = item.Element("pubDate")?.Value;
                if (!string.IsNullOrWhiteSpace(pubDate) && DateTime.TryParse(pubDate, out var parsed))
                    date = parsed.ToLocalTime().Date;

                var textForTag = (title + " " + string.Join(" ", categories)).ToLowerInvariant();
                var tag = textForTag switch
                {
                    _ when textForTag.Contains("snapshot") || textForTag.Contains("pre-release") || textForTag.Contains("release candidate") => "snapshot",
                    _ when textForTag.Contains("update") || textForTag.Contains("patch") => "update",
                    _ when textForTag.Contains("community") || textForTag.Contains("build") => "community",
                    _ => "news"
                };

                list.Add(new NewsItem
                {
                    Id = "community-" + (link.Length > 0 ? link.GetHashCode().ToString("x8") : Guid.NewGuid().ToString("N")),
                    Title = title,
                    Summary = summary,
                    Category = categories.FirstOrDefault() ?? "Minecraft",
                    Tag = tag,
                    Date = date,
                    ImageUrl = string.IsNullOrWhiteSpace(image) ? null : image,
                    ReadMoreUrl = string.IsNullOrWhiteSpace(link) ? "https://www.minecraft.net/en-us" : link,
                    Source = "Minecraft.net · Сообщество",
                    IsFallback = false
                });
            }
        }
        catch
        {
            return new List<NewsItem>();
        }

        return list.OrderByDescending(n => n.Date).Take(MaxItems).ToList();
    }

    private static string? ExtractFirstImage(string html)
    {
        if (string.IsNullOrWhiteSpace(html)) return null;
        var match = Regex.Match(html, @"<img[^>]+src\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase);
        if (!match.Success) return null;
        var url = WebUtility.HtmlDecode(match.Groups[1].Value).Trim();
        if (url.StartsWith("//", StringComparison.Ordinal)) url = "https:" + url;
        return url.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? url : null;
    }

    private static string CleanText(string html)
    {
        if (string.IsNullOrWhiteSpace(html)) return string.Empty;
        var withoutTags = Regex.Replace(html, @"<[^>]+>", " ");
        var decoded = WebUtility.HtmlDecode(withoutTags);
        decoded = Regex.Replace(decoded, @"\s+", " ");
        return Fmt.WithoutCodes(decoded).Trim();
    }

    private static string GetString(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value)) return string.Empty;
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? string.Empty,
            _ => string.Empty
        };
    }

    private static List<NewsItem> Fallback()
    {
        var now = DateTime.Today;
        return new List<NewsItem>
        {
            new()
            {
                Title = "Добро пожаловать в NekoCraft",
                Summary = "Создайте первую сборку, установите моды из Modrinth, Minecraft Inside или CurseForge и начните своё приключение. Всё нужное — в одном уютном лаунчере.",
                Category = "NekoCraft",
                Tag = "news",
                Date = now,
                ReadMoreUrl = "https://www.minecraft.net/",
                Source = "NekoCraft",
                IsFallback = true
            },
            new()
            {
                Title = "Моды и ресурспаки в один клик",
                Summary = "Каталог Modrinth уже внутри: ищите по версии и загрузчику, ставьте контент прямо в нужную сборку — зависимости подтянутся автоматически.",
                Category = "Лаунчер",
                Tag = "news",
                Date = now.AddDays(-2),
                ReadMoreUrl = "https://modrinth.com/",
                Source = "Modrinth",
                IsFallback = true
            },
            new()
            {
                Title = "Forge, Fabric, OptiFine и ваша Java",
                Summary = "Настройки Java и JVM-аргументов работают для всех сборок сразу или для выбранной сборки — как удобнее именно вам.",
                Category = "Советы",
                Tag = "news",
                Date = now.AddDays(-5),
                ReadMoreUrl = "https://www.minecraft.net/",
                Source = "NekoCraft",
                IsFallback = true
            }
        };
    }
}
