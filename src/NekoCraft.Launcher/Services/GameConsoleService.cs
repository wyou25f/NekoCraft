using System.Text.RegularExpressions;
using NekoCraft.Launcher.Models;

namespace NekoCraft.Launcher.Services;

public enum ConsoleLineKind
{
    Info,
    Warning,
    Error,
    System
}

public sealed record ConsoleLine(DateTime Time, string InstanceId, string Text, ConsoleLineKind Kind)
{
    public bool IsImportant => Kind is ConsoleLineKind.Warning or ConsoleLineKind.Error;
}

/// <summary>Живой буфер вывода игры. Хранится в памяти и не мешает файловому latest.log.</summary>
public sealed class GameConsoleService
{
    private const int MaxLines = 6000;
    private static readonly Regex LeadingTime = new(
        @"^\[(?<h>\d{1,2}):(?<m>\d{2}):(?<s>\d{2})\]\s*", RegexOptions.Compiled);
    private readonly object _gate = new();
    private readonly List<ConsoleLine> _lines = new();

    public event EventHandler<ConsoleLine>? LineAdded;
    public event EventHandler? Cleared;

    public void Append(GameInstance instance, string? text, bool isStderr = false)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        text = Fmt.WithoutCodes(text);

        // В логах Minecraft уже есть метка времени — переносим её в колонку,
        // чтобы не печатать дату дважды. Для сырого stdout остаётся время получения.
        var time = DateTime.Now;
        var match = LeadingTime.Match(text);
        if (match.Success &&
            int.TryParse(match.Groups["h"].Value, out var hour) &&
            int.TryParse(match.Groups["m"].Value, out var minute) &&
            int.TryParse(match.Groups["s"].Value, out var second) &&
            hour < 24 && minute < 60 && second < 60)
        {
            time = DateTime.Today.AddHours(hour).AddMinutes(minute).AddSeconds(second);
            text = text[match.Length..];
        }

        if (text.Length > 4000) text = text[..4000] + "…";
        Add(new ConsoleLine(time, instance.Id, text, Classify(text, isStderr)));
    }

    public void AppendSystem(GameInstance instance, string text, DateTime? time = null)
        => Add(new ConsoleLine(time ?? DateTime.Now, instance.Id, text, ConsoleLineKind.System));

    private void Add(ConsoleLine line)
    {
        lock (_gate)
        {
            _lines.Add(line);
            if (_lines.Count > MaxLines)
                _lines.RemoveRange(0, _lines.Count - MaxLines);
        }
        LineAdded?.Invoke(this, line);
    }

    private static ConsoleLineKind Classify(string text, bool isStderr)
    {
        if (Containing(text, "ERROR") || Containing(text, "SEVERE") || Containing(text, "FATAL") ||
            text.Contains("Exception", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Caused by:", StringComparison.OrdinalIgnoreCase))
            return ConsoleLineKind.Error;
        if (Containing(text, "WARN") || isStderr)
            return ConsoleLineKind.Warning;
        return ConsoleLineKind.Info;
    }

    private static bool Containing(string text, string token)
        => text.Contains("[" + token, StringComparison.OrdinalIgnoreCase) ||
           text.Contains("/" + token, StringComparison.OrdinalIgnoreCase) ||
           text.Contains(" " + token + ":", StringComparison.OrdinalIgnoreCase);

    public IReadOnlyList<ConsoleLine> Snapshot(string instanceId)
    {
        lock (_gate)
            return _lines.Where(l => string.Equals(l.InstanceId, instanceId, StringComparison.Ordinal)).ToList();
    }

    public void Clear(string? instanceId = null)
    {
        lock (_gate)
        {
            if (string.IsNullOrEmpty(instanceId)) _lines.Clear();
            else _lines.RemoveAll(l => string.Equals(l.InstanceId, instanceId, StringComparison.Ordinal));
        }
        Cleared?.Invoke(this, EventArgs.Empty);
    }
}
