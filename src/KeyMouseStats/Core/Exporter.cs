using System.Globalization;
using System.Text;
using System.Text.Json;

namespace KeyMouseStats.Core;

public static class Exporter
{
    public static string DefaultCsvPath(AppPaths paths, string date)
        => Path.Combine(paths.ExportDir, $"KeyMouseStats-{date}.csv");

    public static string ExportCsv(AppPaths paths, DailyStats stats, string? outputPath = null)
    {
        Directory.CreateDirectory(paths.ExportDir);
        string path = ResolveOutput(outputPath, DefaultCsvPath(paths, stats.Date));
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var sb = new StringBuilder(2048);
        sb.AppendLine("date,category,item,count");
        string date = stats.Date;

        foreach (var kv in SortedDescending(stats.Keyboard))
        {
            AppendCsv(sb, date, "keyboard", kv.Key, kv.Value);
        }

        var writtenMouse = new HashSet<string>(StringComparer.Ordinal);
        foreach (string button in KeyNames.MouseButtonKeys)
        {
            AppendCsv(sb, date, "mouse_button", button, DailyStats.Get(stats.MouseButtons, button));
            writtenMouse.Add(button);
        }
        foreach (var kv in SortedDescending(stats.MouseButtons))
        {
            if (writtenMouse.Add(kv.Key)) AppendCsv(sb, date, "mouse_button", kv.Key, kv.Value);
        }

        var writtenWheel = new HashSet<string>(StringComparer.Ordinal);
        foreach (string wheel in KeyNames.WheelKeys)
        {
            AppendCsv(sb, date, "wheel", wheel, DailyStats.Get(stats.Wheel, wheel));
            writtenWheel.Add(wheel);
        }
        foreach (var kv in SortedDescending(stats.Wheel))
        {
            if (writtenWheel.Add(kv.Key)) AppendCsv(sb, date, "wheel", kv.Key, kv.Value);
        }

        AppendCsv(sb, date, "summary", "total_key_presses", stats.TotalKeyPresses);
        AppendCsv(sb, date, "summary", "total_mouse_clicks", stats.TotalMouseClicks);
        AppendCsv(sb, date, "summary", "total_wheel_notches", stats.TotalWheelNotches);
        AppendCsv(sb, date, "summary", "total_input_events", stats.TotalInputEvents);

        AppendCsv(sb, date, "duration_seconds", "screen_on_seconds", stats.ScreenOnSeconds);
        AppendCsv(sb, date, "duration_seconds", "active_seconds", stats.ActiveSeconds);
        AppendCsv(sb, date, "duration_seconds", "idle_seconds", stats.IdleSeconds);
        AppendCsv(sb, date, "duration_seconds", "locked_seconds", stats.LockedSeconds);
        AppendCsv(sb, date, "duration_seconds", "screen_off_seconds", stats.ScreenOffSeconds);
        AppendCsv(sb, date, "duration_seconds", "keep_awake_seconds", stats.KeepAwakeSeconds);
        AppendCsv(sb, date, "duration_seconds", "runtime_seconds", stats.RuntimeSeconds);

        // UTF-8 BOM helps Excel on Windows detect the encoding reliably.
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        return path;
    }

    public static string ExportJson(AppPaths paths, DailyStats stats, string? outputPath = null)
    {
        Directory.CreateDirectory(paths.ExportDir);
        string path = ResolveOutput(outputPath, Path.Combine(paths.ExportDir, $"KeyMouseStats-{stats.Date}.json"));
        string? dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, StatsStore.Serialize(stats));
        return path;
    }

    private static string ResolveOutput(string? outputPath, string fallback)
    {
        if (string.IsNullOrWhiteSpace(outputPath)) return fallback;
        return Path.GetFullPath(outputPath);
    }

    private static void AppendCsv(StringBuilder sb, string date, string category, string item, long value)
    {
        sb.Append(Csv(date)).Append(',')
          .Append(Csv(category)).Append(',')
          .Append(Csv(item)).Append(',')
          .Append(value.ToString(CultureInfo.InvariantCulture)).Append('\n');
    }

    private static string Csv(string value)
    {
        if (value.IndexOfAny([',', '"', '\n', '\r']) < 0) return value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    public static List<KeyValuePair<string, int>> SortedDescending(Dictionary<string, int> map)
    {
        var list = new List<KeyValuePair<string, int>>(map.Count);
        foreach (var pair in map)
        {
            if (pair.Value > 0) list.Add(pair);
        }
        list.Sort(static (a, b) =>
        {
            int c = b.Value.CompareTo(a.Value);
            return c != 0 ? c : string.CompareOrdinal(a.Key, b.Key);
        });
        return list;
    }
}