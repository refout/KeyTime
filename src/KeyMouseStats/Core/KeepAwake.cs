using System.Globalization;

namespace KeyMouseStats.Core;

public static class KeepAwakeMode
{
    public const int Off = 0;
    public const int Timed = 1;
    public const int On = 2;
}

public readonly record struct KeepAwakeInfo(int Mode, int RemainingSeconds, int NextMode, int NextDurationSeconds)
{
    public bool IsActive => Mode != KeepAwakeMode.Off;
    public bool IsTimed => Mode == KeepAwakeMode.Timed;

    public string ModeName => Mode switch
    {
        KeepAwakeMode.Timed => "限时",
        KeepAwakeMode.On => "常开",
        _ => "关闭",
    };

    public string ShortStatus
    {
        get
        {
            if (Mode == KeepAwakeMode.Off) return "关闭";
            if (Mode == KeepAwakeMode.On) return "常开";
            return "限时 · 剩余 " + StatsText.Clock(RemainingSeconds);
        }
    }

    public string NextLabel
    {
        get
        {
            if (NextMode == KeepAwakeMode.Off) return "关闭";
            if (NextMode == KeepAwakeMode.On) return "常开";
            return NextDurationSeconds >= 3600
                ? string.Create(CultureInfo.InvariantCulture, $"{NextDurationSeconds / 3600} 小时")
                : string.Create(CultureInfo.InvariantCulture, $"{NextDurationSeconds / 60} 分钟");
        }
    }
}

public static class KeepAwakePolicy
{
    /// <summary>Cycle order: 关 → 30 分钟 → 1 小时 → 2 小时 → 常开 → 关.</summary>
    public static int StepCount => 5;

    public static (int Mode, int DurationSeconds) ForStep(int step)
    {
        int s = ((step % StepCount) + StepCount) % StepCount;
        return s switch
        {
            1 => (KeepAwakeMode.Timed, 30 * 60),
            2 => (KeepAwakeMode.Timed, 60 * 60),
            3 => (KeepAwakeMode.Timed, 120 * 60),
            4 => (KeepAwakeMode.On, 0),
            _ => (KeepAwakeMode.Off, 0),
        };
    }

    public static bool TryParseDuration(string text, out int seconds)
    {
        seconds = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        text = text.Trim().ToLowerInvariant();
        if (text.EndsWith('s')) text = text[..^1];
        else if (text.EndsWith('m')) { text = text[..^1]; seconds = 60; }
        else if (text.EndsWith('h')) { text = text[..^1]; seconds = 3600; }
        else return false;

        if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int value) || value <= 0)
            return false;

        long total = (long)value * (seconds == 0 ? 1 : seconds);
        if (total > 24 * 3600) total = 24 * 3600;
        seconds = (int)total;
        return true;
    }
}