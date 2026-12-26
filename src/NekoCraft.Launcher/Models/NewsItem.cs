using System.Text.Json.Serialization;
using NekoCraft.Launcher.Services;

namespace NekoCraft.Launcher.Models;

public sealed class NewsItem
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Title { get; init; } = string.Empty;
    public string Summary { get; init; } = string.Empty;
    public string Category { get; init; } = "Minecraft";
    public string Tag { get; init; } = "news";
    public DateTime Date { get; init; } = DateTime.Today;
    public string? ImageUrl { get; init; }
    public string ReadMoreUrl { get; init; } = "https://www.minecraft.net/";
    public string Source { get; init; } = "Minecraft.net";
    public bool IsFallback { get; init; }

    [JsonIgnore] public string DateText => Fmt.Date(Date);
    [JsonIgnore] public string TagText => Tag.ToLowerInvariant() switch
    {
        "patch_notes" or "update" => "Обновление",
        "java" => "Java",
        "bedrock" => "Bedrock",
        "marketplace" => "Маркетплейс",
        "snapshot" => "Снимок",
        "community" => "Сообщество",
        "release" => "Релиз",
        "mod" or "mods" => "Моды",
        _ => "Новость"
    };
    [JsonIgnore] public bool HasImage => !string.IsNullOrWhiteSpace(ImageUrl);
}
