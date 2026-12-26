using System.Globalization;
using System.Text.RegularExpressions;

namespace NekoCraft.Launcher.Services;

public static partial class Fmt
{
    private static readonly CultureInfo Ru = CultureInfo.GetCultureInfo("ru-RU");
    private static readonly string[] Months =
    {
        "января", "февраля", "марта", "апреля", "мая", "июня",
        "июля", "августа", "сентября", "октября", "ноября", "декабря"
    };
    private static readonly string[] MonthsNominative =
    {
        "Январь", "Февраль", "Март", "Апрель", "Май", "Июнь",
        "Июль", "Август", "Сентябрь", "Октябрь", "Ноябрь", "Декабрь"
    };
    private static readonly string[] Weekdays = { "понедельник", "вторник", "среда", "четверг", "пятница", "суббота", "воскресенье" };

    public static string Bytes(long bytes)
    {
        if (bytes < 0) bytes = 0;
        string[] units = { "Б", "КБ", "МБ", "ГБ", "ТБ" };
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        var format = unit == 0 ? "0" : value >= 100 ? "0" : value >= 10 ? "0.#" : "0.##";
        return $"{value.ToString(format, Ru)} {units[unit]}";
    }

    public static string Speed(long bytesPerSecond) => $"{Bytes(bytesPerSecond)}/с";

    public static string Compact(long number)
    {
        if (number >= 1_000_000_000) return $"{(number / 1_000_000_000d).ToString("0.#", Ru)} млрд";
        if (number >= 1_000_000) return $"{(number / 1_000_000d).ToString("0.#", Ru)} млн";
        if (number >= 1_000) return $"{(number / 1_000d).ToString("0.#", Ru)} тыс.";
        return number.ToString("N0", Ru);
    }

    public static string Date(DateTime date) => $"{date.Day} {Months[Math.Clamp(date.Month - 1, 0, 11)]}";

    public static string DateShort(DateTime date) => $"{date.Day:00}.{date.Month:00}.{date.Year}";

    public static string MonthTitle(DateTime date) => MonthsNominative[date.Month - 1];

    public static string Today(DateTime date) => $"{Capitalize(Weekdays[(int)date.DayOfWeek == 0 ? 6 : (int)date.DayOfWeek - 1])}, {date.Day} {Months[date.Month - 1]}";

    public static string Ago(DateTime? date)
    {
        if (date is null) return "ещё не запускался";
        var span = DateTime.UtcNow - date.Value.ToUniversalTime();
        if (span.TotalMinutes < 2) return "только что";
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes} мин назад";
        if (span.TotalHours < 24) return $"{(int)span.TotalHours} ч назад";
        if (span.TotalDays < 7) return $"{(int)span.TotalDays} дн назад";
        return date.Value.ToLocalTime().ToString("d MMMM", Ru);
    }

    public static string Capitalize(string s)
        => string.IsNullOrEmpty(s) ? s : char.ToUpper(s[0], Ru) + s[1..];

    public static string WithoutCodes(string? text)
        => string.IsNullOrWhiteSpace(text) ? string.Empty : MinecraftCodeRegex().Replace(text, string.Empty).Trim();

    public static string FileSizeOf(string path)
    {
        try { return File.Exists(path) ? Bytes(new FileInfo(path).Length) : "—"; }
        catch { return "—"; }
    }

    public static string ListBytes(long bytes) => Bytes(bytes);

    [GeneratedRegex("§.")]
    private static partial Regex MinecraftCodeRegex();
}
