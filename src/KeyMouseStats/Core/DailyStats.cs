using System.Globalization;
using System.Text.Json.Serialization;

namespace KeyMouseStats.Core;

/// <summary>All counters collected for one local calendar day.</summary>
public sealed class DailyStats
{
    public int Version { get; set; } = 1;
    public string Date { get; set; } = "";

    /// <summary>Key name -> non-injected key-down count (auto-repeat included).</summary>
    public Dictionary<string, int> Keyboard { get; set; } = new();

    /// <summary>Left / Right / Middle / X1 / X2 -> count.</summary>
    public Dictionary<string, int> MouseButtons { get; set; } = new();

    /// <summary>Up / Down / Left / Right -> wheel notch count.</summary>
    public Dictionary<string, int> Wheel { get; set; } = new();

    /// <summary>Seconds the session was unlocked and the display was on.</summary>
    public long ScreenOnSeconds { get; set; }

    /// <summary>Seconds with input activity (last input within 60 seconds) while screen was on.</summary>
    public long ActiveSeconds { get; set; }

    /// <summary>Seconds with screen on but no input for more than 60 seconds.</summary>
    public long IdleSeconds { get; set; }

    /// <summary>Seconds while locked, on the secure desktop, or disconnected.</summary>
    public long LockedSeconds { get; set; }

    /// <summary>Seconds while the user session was unlocked but the display was off.</summary>
    public long ScreenOffSeconds { get; set; }

    /// <summary>Seconds during which keep-awake was actively holding the display on.</summary>
    public long KeepAwakeSeconds { get; set; }

    /// <summary>Seconds the collection daemon was running (includes locked time).</summary>
    public long RuntimeSeconds { get; set; }

    public string? FirstInputAt { get; set; }
    public string? LastInputAt { get; set; }
    public string UpdatedAt { get; set; } = "";

    [JsonIgnore]
    public long TotalKeyPresses => Sum(Keyboard);

    [JsonIgnore]
    public long TotalMouseClicks => Sum(MouseButtons);

    [JsonIgnore]
    public long TotalWheelNotches => Sum(Wheel);

    [JsonIgnore]
    public long TotalInputEvents => TotalKeyPresses + TotalMouseClicks + TotalWheelNotches;

    public static long Sum(Dictionary<string, int> map)
    {
        long total = 0;
        foreach (var pair in map)
        {
            if (pair.Value > 0) total += pair.Value;
        }
        return total;
    }

    public static int Get(Dictionary<string, int> map, string key) => map.TryGetValue(key, out var v) ? v : 0;

    public void Normalize(string date)
    {
        Date = date;
        Version = 1;
        Keyboard ??= new Dictionary<string, int>();
        MouseButtons ??= new Dictionary<string, int>();
        Wheel ??= new Dictionary<string, int>();
        RemoveNonPositive(Keyboard);
        RemoveNonPositive(MouseButtons);
        RemoveNonPositive(Wheel);
        if (ScreenOnSeconds < 0) ScreenOnSeconds = 0;
        if (ActiveSeconds < 0) ActiveSeconds = 0;
        if (IdleSeconds < 0) IdleSeconds = 0;
        if (LockedSeconds < 0) LockedSeconds = 0;
        if (ScreenOffSeconds < 0) ScreenOffSeconds = 0;
        if (KeepAwakeSeconds < 0) KeepAwakeSeconds = 0;
        if (RuntimeSeconds < 0) RuntimeSeconds = 0;
    }

    private static void RemoveNonPositive(Dictionary<string, int> map)
    {
        if (map.Count == 0) return;
        var dead = new List<string>();
        foreach (var pair in map)
        {
            if (pair.Value <= 0) dead.Add(pair.Key);
        }
        foreach (var key in dead) map.Remove(key);
    }
}

public static class StatsText
{
    public static string Timestamp(DateTime localTime)
        => localTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    public static string Duration(long seconds)
    {
        if (seconds < 0) seconds = 0;
        long h = seconds / 3600;
        long m = seconds % 3600 / 60;
        long s = seconds % 60;
        if (h > 0) return string.Create(CultureInfo.InvariantCulture, $"{h}h {m:00}m");
        if (m > 0) return string.Create(CultureInfo.InvariantCulture, $"{m}m {s:00}s");
        return string.Create(CultureInfo.InvariantCulture, $"{s}s");
    }

    public static string DurationLong(long seconds)
    {
        if (seconds < 0) seconds = 0;
        long h = seconds / 3600;
        long m = seconds % 3600 / 60;
        long s = seconds % 60;
        return string.Create(CultureInfo.InvariantCulture, $"{h}h {m:00}m {s:00}s");
    }

    public static string Clock(long seconds)
    {
        if (seconds < 0) seconds = 0;
        long h = seconds / 3600;
        long m = seconds % 3600 / 60;
        long s = seconds % 60;
        return string.Create(CultureInfo.InvariantCulture, $"{h:00}:{m:00}:{s:00}");
    }

    public static string Number(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

    public static string Weekday(DateTime date) => date.DayOfWeek switch
    {
        DayOfWeek.Monday => "周一",
        DayOfWeek.Tuesday => "周二",
        DayOfWeek.Wednesday => "周三",
        DayOfWeek.Thursday => "周四",
        DayOfWeek.Friday => "周五",
        DayOfWeek.Saturday => "周六",
        _ => "周日",
    };

    public static string HumanDate(DateOnly date)
    {
        var dt = date.ToDateTime(TimeOnly.MinValue);
        return $"{date:yyyy-MM-dd}（{Weekday(dt)}）";
    }

    public static string RelTime(DateTime timestamp, DateTime now)
    {
        double sec = Math.Max(0, (now - timestamp).TotalSeconds);
        if (sec < 1.5) return "刚刚";
        if (sec < 60) return string.Create(CultureInfo.InvariantCulture, $"{sec:F0} 秒前");
        if (sec < 3600) return string.Create(CultureInfo.InvariantCulture, $"{sec / 60:F0} 分钟前");
        return timestamp.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
    }
}