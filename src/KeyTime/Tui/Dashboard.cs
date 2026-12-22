using System.Globalization;
using KeyTime.Core;

namespace KeyTime.Tui;

public sealed class TuiModel
{
    public DateOnly SelectedDate { get; set; }
    public DateOnly Today { get; set; }
    public bool FollowToday { get; set; } = true;
    public DailyStats Stats { get; set; } = new();
    public bool StatsExists { get; set; }
    public DateTime? StatsMtime { get; set; }
    public string? StatsError { get; set; }
    public DaemonStatus? Daemon { get; set; }
    public bool AutoStartEnabled { get; set; }
    public bool AutoStartMatches { get; set; }
    public int View { get; set; } // 0 = overview, 1 = keyboard detail
    public int KeyPage { get; set; }
    public string? Toast { get; set; }
    public bool ToastError { get; set; }
    public DateTime Now { get; set; } = DateTime.Now;
    public bool Interactive { get; set; } = true;
}

public readonly record struct TuiRenderInfo(bool TooSmall, int KeysPerPage, int TotalKeyPages, int KeyPage);

public static class Dashboard
{
    public const int MinWidth = 80;
    public const int MinHeight = 26;

    private sealed record Card(string Title, Style Color, string Value, string Sub);

    public static TuiRenderInfo Render(Screen s, TuiModel m)
    {
        int w = s.Width;
        int h = s.Height;

        bool fourAcross = w >= 92;
        int minH = fourAcross ? MinHeight : 30;
        if (w < MinWidth || h < minH)
        {
            RenderTooSmall(s, minH);
            return new TuiRenderInfo(true, 1, 1, 0);
        }

        if (m.View == 1)
        {
            return RenderKeyboardView(s, m);
        }
        return RenderOverview(s, m, fourAcross);
    }

    private static void RenderTooSmall(Screen s, int minH)
    {
        s.Clear();
        int cy = s.Height / 2;
        Center(s, cy - 1, "终端窗口太小", Style.Title);
        Center(s, cy, $"请放大到至少 80×{minH}（推荐 110×32）", Style.Dim);
        Center(s, cy + 1, "Q 退出", Style.Dim);
    }

    private static void Center(Screen s, int y, string text, Style style)
    {
        int tw = Screen.DisplayWidth(text);
        int x = Math.Max(0, (s.Width - tw) / 2);
        s.Put(x, y, text, style);
    }

    // ================================================================== overview

    private static TuiRenderInfo RenderOverview(Screen s, TuiModel m, bool fourAcross)
    {
        int w = s.Width;
        int h = s.Height;
        int cardH = fourAcross ? 4 : 8;
        // Row 0 is a breathing-space margin above the frame; frame occupies rows 1 .. h-3;
        // footer shortcuts + clock live on row h-2 and toasts on row h-1.
        int k = h - 12 - cardH;
        int frameH = h - 3;
        int innerW = w - 4;
        int leftW = (int)(innerW * 0.52);
        int sepX = 2 + leftW + 1;
        int rightX = sepX + 2;
        int rightW = (w - 2) - rightX;

        s.Clear();
        s.Box(0, 1, w, frameH, title: null, borderStyle: Style.Border);

        // Cards
        var stats = m.Stats;
        long totalKeys = stats.TotalKeyPresses;
        long totalMouse = stats.TotalMouseClicks;
        long totalWheel = stats.TotalWheelNotches;
        int distinctKeys = CountPositive(stats.Keyboard);
        double activePct = stats.ScreenOnSeconds > 0 ? Math.Clamp(stats.ActiveSeconds * 100.0 / stats.ScreenOnSeconds, 0, 100) : 0;

        string? emptySub = m.StatsError != null ? "读取失败" : (!m.StatsExists ? "暂无记录" : null);

        var cards = new[]
        {
            new Card("键盘按键", Style.Accent, $"{StatsText.Number(totalKeys)} 次", emptySub ?? $"{distinctKeys} 种按键"),
            new Card("鼠标点击", Style.Magenta, $"{StatsText.Number(totalMouse)} 次",
                emptySub ?? $"左 {StatsText.Number(DailyStats.Get(stats.MouseButtons, "Left"))}·右 {StatsText.Number(DailyStats.Get(stats.MouseButtons, "Right"))}·中 {StatsText.Number(DailyStats.Get(stats.MouseButtons, "Middle"))}"),
            new Card("滚轮滚动", Style.Yellow, $"{StatsText.Number(totalWheel)} 格",
                emptySub ?? $"上 {StatsText.Number(DailyStats.Get(stats.Wheel, "Up"))}·下 {StatsText.Number(DailyStats.Get(stats.Wheel, "Down"))}·横 {StatsText.Number(DailyStats.Get(stats.Wheel, "Left") + DailyStats.Get(stats.Wheel, "Right"))}"),
            new Card("活跃时长", Style.Green, StatsText.Duration(stats.ActiveSeconds),
                emptySub ?? $"亮屏 {StatsText.Duration(stats.ScreenOnSeconds)}·活跃 {activePct:F0}%"),
        };

        if (fourAcross)
        {
            int gap = 1;
            int cardW = (innerW - gap * 3) / 4;
            int rem = innerW - (cardW * 4 + gap * 3);
            int x = 2;
            for (int i = 0; i < 4; i++)
            {
                int cw = cardW + (i == 0 ? rem : 0);
                RenderCard(s, x, 2, cw, cards[i]);
                x += cw + gap;
            }
        }
        else
        {
            int gap = 1;
            int cardW = (innerW - gap) / 2;
            int rem = innerW - (cardW * 2 + gap);
            RenderCard(s, 2, 2, cardW + rem, cards[0]);
            RenderCard(s, 2 + cardW + rem + gap, 2, cardW, cards[1]);
            RenderCard(s, 2, 6, cardW + rem, cards[2]);
            RenderCard(s, 2 + cardW + rem + gap, 6, cardW, cards[3]);
        }

        int divider1 = 2 + cardH;
        s.Separator(divider1);
        int secHeaderY = divider1 + 1;
        int contentY = secHeaderY + 1;

        // Vertical split only between the keyboard and mouse blocks; the time block below spans full width.
        int divider2 = contentY + k;
        for (int y = secHeaderY; y < divider2; y++)
        {
            s.Put(sepX, y, "│", Style.Border);
        }

        var sorted = SortedKeys(stats);
        int topCount = Math.Min(sorted.Count, k);
        s.Put(2, secHeaderY, " 键盘频率", Style.Title);
        s.Put(2 + Screen.DisplayWidth(" 键盘频率"), secHeaderY, topCount > 0 ? $" Top {topCount}" : "", Style.Dim);
        s.Put(rightX, secHeaderY, " 鼠标与滚轮", Style.Title);

        RenderTopKeys(s, 2, contentY, leftW, k, sorted, totalKeys);
        RenderMouseBlock(s, rightX, contentY, rightW, k, stats);

        s.Separator(divider2);
        int timeHeaderY = divider2 + 1;
        RenderTimeBlock(s, m, 2, w - 4, timeHeaderY);

        RenderFooter(s, m, keyboardView: false);
        return new TuiRenderInfo(false, k, 1, 0);
    }

    private static void RenderCard(Screen s, int x, int y, int width, Card card)
    {
        s.Box(x, y, width, 4, card.Title, card.Color);
        s.PutAligned(x + 2, width - 4, y + 1, card.Value, Style.White, false);
        if (Screen.DisplayWidth(card.Value) < width - 4)
        {
            int vx = x + 2 + Screen.DisplayWidth(card.Value);
            // Color the trailing unit (" 次" / " 格") dimmer when it fits; durations ("1h 06m") keep their original text.
            bool hasCjkUnit = card.Value.Length > 2 && card.Value[^2] == ' ' && (card.Value[^1] == '次' || card.Value[^1] == '格');
            if (hasCjkUnit)
            {
                int unitStart = vx - 3; // one space + one double-width glyph
                if (unitStart > x + 2)
                {
                    s.Put(unitStart, y + 1, card.Value[^2..], Style.Dim);
                }
            }
        }
        s.PutAligned(x + 2, width - 3, y + 2, card.Sub, Style.Dim, false);
    }

    private static void RenderTopKeys(Screen s, int x, int y, int width, int rows, List<KeyValuePair<string, int>> sorted, long totalKeys)
    {
        if (sorted.Count == 0)
        {
            s.Put(x + 1, y, "暂无键盘输入记录", Style.Dim);
            return;
        }

        int rankW = 3;
        int keyW = width >= 44 ? 9 : 7;
        int countW = width >= 44 ? 8 : 7;
        int pctW = 4;
        int barW = width - (rankW + keyW + countW + pctW + 4);
        if (barW < 4) return;

        int maxCount = sorted[0].Value;
        int shown = Math.Min(rows, sorted.Count);

        for (int i = 0; i < shown; i++)
        {
            var kv = sorted[i];
            int rowY = y + i;
            int cx = x;

            s.Put(cx, rowY, string.Create(CultureInfo.InvariantCulture, $"{i + 1,2}."), i < 3 ? Style.Yellow : Style.Dim);
            cx += rankW + 1;
            s.PutAligned(cx, keyW, rowY, kv.Key, Style.White, false);
            cx += keyW + 1;
            s.PutAligned(cx, countW, rowY, StatsText.Number(kv.Value), Style.Accent, true);
            cx += countW + 1;

            int blocks = maxCount > 0 ? (int)Math.Round(kv.Value * (double)barW / maxCount) : 0;
            if (kv.Value > 0) blocks = Math.Max(1, blocks);
            blocks = Math.Min(barW, blocks);
            s.Fill(cx, rowY, blocks, '█', Style.BarKey);
            s.Fill(cx + blocks, rowY, barW - blocks, '░', Style.Track);
            cx += barW + 1;

            int pct = totalKeys > 0 ? (int)Math.Round(kv.Value * 100.0 / totalKeys) : 0;
            if (pct > 100) pct = 100;
            s.PutAligned(cx, pctW, rowY, string.Create(CultureInfo.InvariantCulture, $"{pct,3}%"), Style.Dim, true);
        }
    }

    private static void RenderMouseBlock(Screen s, int x, int y, int width, int rows, DailyStats stats)
    {
        long totalMouse = stats.TotalMouseClicks;
        long totalWheel = stats.TotalWheelNotches;
        bool full = rows >= 10;
        int countW = 7;
        int pctW = 4;
        int labelW = 6;

        if (full)
        {
            string[] buttons = ["Left", "Right", "Middle", "X1", "X2"];
            for (int i = 0; i < buttons.Length; i++)
            {
                string key = buttons[i];
                PutBarRow(s, x, y + i, width, KeyNames.MouseButtonLabel(key), labelW, DailyStats.Get(stats.MouseButtons, key),
                    totalMouse, Style.BarMouse, countW, pctW);
            }

            int wy = y + 5;
            int wx = s.Put(x, wy, "滚轮", Style.White);
            s.Put(wx + 1, wy, $"共 {StatsText.Number(totalWheel)} 格", Style.Yellow);

            string[] wheels = ["Up", "Down", "Left", "Right"];
            for (int i = 0; i < wheels.Length; i++)
            {
                string key = wheels[i];
                PutBarRow(s, x, y + 6 + i, width, KeyNames.WheelLabel(key), labelW, DailyStats.Get(stats.Wheel, key),
                    totalWheel, Style.BarWheel, countW, pctW);
            }
        }
        else
        {
            // Compact layout for shorter terminals: 8 rows.
            string[] top = ["Left", "Right", "Middle"];
            for (int i = 0; i < top.Length; i++)
            {
                string key = top[i];
                PutBarRow(s, x, y + i, width, KeyNames.MouseButtonLabel(key), labelW, DailyStats.Get(stats.MouseButtons, key),
                    totalMouse, Style.BarMouse, countW, pctW);
            }

            int sideY = y + 3;
            int cx = s.Put(x, sideY, "侧键1 ", Style.White);
            cx = s.Put(cx, sideY, StatsText.Number(DailyStats.Get(stats.MouseButtons, "X1")), Style.Magenta);
            cx = s.Put(cx + 2, sideY, "· 侧键2 ", Style.White);
            s.Put(cx, sideY, StatsText.Number(DailyStats.Get(stats.MouseButtons, "X2")), Style.Magenta);

            int wy = y + 4;
            int wx = s.Put(x, wy, "滚轮", Style.White);
            s.Put(wx + 1, wy, $"共 {StatsText.Number(totalWheel)} 格", Style.Yellow);

            PutBarRow(s, x, y + 5, width, "上滚", labelW, DailyStats.Get(stats.Wheel, "Up"), totalWheel, Style.BarWheel, countW, pctW);
            PutBarRow(s, x, y + 6, width, "下滚", labelW, DailyStats.Get(stats.Wheel, "Down"), totalWheel, Style.BarWheel, countW, pctW);

            int hy = y + 7;
            cx = s.Put(x, hy, "左滚 ", Style.White);
            cx = s.Put(cx, hy, StatsText.Number(DailyStats.Get(stats.Wheel, "Left")), Style.Yellow);
            cx = s.Put(cx + 2, hy, "· 右滚 ", Style.White);
            s.Put(cx, hy, StatsText.Number(DailyStats.Get(stats.Wheel, "Right")), Style.Yellow);
        }
    }

    private static void PutBarRow(Screen s, int x, int y, int width, string label, int labelW, int value, long total,
        Style barStyle, int countW, int pctW)
    {
        int barW = width - (labelW + countW + pctW + 3);
        if (barW < 3) return;

        int cx = x;
        s.PutAligned(cx, labelW, y, label, Style.White, false);
        cx += labelW + 1;

        int blocks = total > 0 ? (int)Math.Round(value * (double)barW / total) : 0;
        if (value > 0) blocks = Math.Max(1, blocks);
        blocks = Math.Clamp(blocks, 0, barW);
        s.Fill(cx, y, blocks, '█', barStyle);
        s.Fill(cx + blocks, y, barW - blocks, '░', Style.Track);
        cx += barW + 1;

        s.PutAligned(cx, countW, y, StatsText.Number(value), value > 0 ? Style.White : Style.Dim, true);
        cx += countW + 1;

        int pct = total > 0 ? (int)Math.Round(value * 100.0 / total) : 0;
        if (pct > 100) pct = 100;
        s.PutAligned(cx, pctW, y, string.Create(CultureInfo.InvariantCulture, $"{pct,3}%"), Style.Dim, true);
    }

    private static void RenderTimeBlock(Screen s, TuiModel m, int x, int width, int headerY)
    {
        var stats = m.Stats;
        s.Put(x, headerY, " 时长统计", Style.Title);

        double activePct = stats.ScreenOnSeconds > 0 ? Math.Clamp(stats.ActiveSeconds * 100.0 / stats.ScreenOnSeconds, 0, 100) : 0;
        int y1 = headerY + 1;
        int y2 = headerY + 2;
        int y3 = headerY + 3;

        // Row 1: screen-on time is the headline number, followed by active / idle / locked splits.
        int cx = x;
        cx = s.Put(cx, y1, " 亮屏时间 ", Style.Dim);
        cx = s.Put(cx, y1, StatsText.Duration(stats.ScreenOnSeconds), Style.White);
        cx = s.Put(cx, y1, "   活跃 ", Style.Dim);
        cx = s.Put(cx, y1, StatsText.Duration(stats.ActiveSeconds), Style.Green);
        s.Put(cx, y1, string.Create(CultureInfo.InvariantCulture, $" ({activePct:F0}%)"), Style.Dim);

        cx = s.Put(cx, y1, "   空闲 ", Style.Dim);
        cx = s.Put(cx, y1, StatsText.Duration(stats.IdleSeconds), Style.White);
        cx = s.Put(cx, y1, "   锁屏/离开 ", Style.Dim);
        cx = s.Put(cx, y1, StatsText.Duration(stats.LockedSeconds), Style.White);
        if (stats.ScreenOffSeconds > 0 && cx + 8 < x + width)
        {
            cx = s.Put(cx, y1, "   熄屏 ", Style.Dim);
            s.Put(cx, y1, StatsText.Duration(stats.ScreenOffSeconds), Style.White);
        }

        // Row 2: active ratio bar across the full width.
        int barW = Math.Max(4, width - 12);
        int blocks = (int)Math.Round(activePct * barW / 100.0);
        blocks = Math.Clamp(blocks, 0, barW);
        cx = s.Put(x, y2, " 活跃率 ", Style.Dim);
        s.Fill(cx, y2, blocks, '█', Style.BarTime);
        s.Fill(cx + blocks, y2, barW - blocks, '░', Style.Track);
        s.Put(cx + barW + 1, y2, string.Create(CultureInfo.InvariantCulture, $"{activePct,3:F0}%"), Style.Green);

        // Row 3: first / last input times, or a quiet empty-state line.
        if (stats.FirstInputAt != null || stats.LastInputAt != null)
        {
            cx = s.Put(x, y3, " 首次输入 ", Style.Dim);
            cx = s.Put(cx, y3, TimeOfDay(stats.FirstInputAt), Style.White);
            cx = s.Put(cx, y3, "   最近输入 ", Style.Dim);
            cx = s.Put(cx, y3, TimeOfDay(stats.LastInputAt), Style.White);
            if (cx + 14 < x + width)
            {
                cx = s.Put(cx, y3, "   后台运行 ", Style.Dim);
                s.Put(cx, y3, StatsText.Duration(stats.RuntimeSeconds), Style.White);
            }
        }
        else
        {
            s.Put(x, y3, " 今日暂无输入记录", Style.Dim);
        }
    }

    private static string TimeOfDay(string? timestamp)
        => timestamp != null && timestamp.Length >= 8 ? timestamp[^8..] : "—";

    // ================================================================== keyboard detail view

    private static TuiRenderInfo RenderKeyboardView(Screen s, TuiModel m)
    {
        int w = s.Width;
        int h = s.Height;
        int frameH = h - 3; // frame occupies rows 1 .. h-3, row 0 is a top margin

        s.Clear();
        s.Box(0, 1, w, frameH, title: null, borderStyle: Style.Border);

        var sorted = SortedKeys(m.Stats);
        int totalKeys = (int)Math.Min(int.MaxValue, m.Stats.TotalKeyPresses);
        int cols = w >= 116 ? 3 : 2;
        int gap = 2;
        int innerW = w - 4;
        int colW = (innerW - gap * (cols - 1)) / cols;
        int rowsAvailable = (h - 4) - 4 + 1; // content rows 4 .. h-4
        int perPage = Math.Max(1, cols * rowsAvailable);
        int pages = Math.Max(1, (sorted.Count + perPage - 1) / perPage);
        int page = Math.Clamp(m.KeyPage, 0, pages - 1);

        int lx = 2;
        int lxAfter = s.Put(lx, 2, " 键盘按键明细", Style.Title);
        s.Put(lxAfter, 2, $"  共 {sorted.Count} 种 · 总计 {StatsText.Number(totalKeys)} 次", Style.Dim);
        string pageText = sorted.Count == 0 ? "暂无记录" : $"第 {page + 1} / {pages} 页";
        s.PutAligned(4, w - 8, 2, pageText, Style.Accent, true);
        s.Separator(3);

        if (sorted.Count == 0)
        {
            s.Put(2, 4, " 这一天还没有键盘输入记录。", Style.Dim);
            RenderFooter(s, m, keyboardView: true, extraKey: "↑/↓", extraLabel: "翻页");
            return new TuiRenderInfo(false, perPage, pages, page);
        }

        int maxCount = sorted[0].Value;
        int start = page * perPage;
        int keyW = colW >= 44 ? 12 : 10;
        int countW = 7;
        int rankW = 4; // "  1." ... "100."
        int barW = colW - (rankW + keyW + countW + 3);
        if (barW < 3) barW = 3;

        for (int idx = start; idx < Math.Min(sorted.Count, start + perPage); idx++)
        {
            int local = idx - start;
            int col = local / rowsAvailable;
            int row = local % rowsAvailable;
            if (col >= cols) break;

            int x = 2 + col * (colW + gap);
            int y = 4 + row;
            var kv = sorted[idx];
            int cx = x;

            s.PutAligned(cx, rankW, y, string.Create(CultureInfo.InvariantCulture, $"{idx + 1,3}."), idx < 3 ? Style.Yellow : Style.Dim, true);
            cx += rankW + 1;
            s.PutAligned(cx, keyW, y, kv.Key, Style.White, false);
            cx += keyW + 1;

            int blocks = maxCount > 0 ? (int)Math.Round(kv.Value * (double)barW / maxCount) : 0;
            if (kv.Value > 0) blocks = Math.Max(1, blocks);
            blocks = Math.Clamp(blocks, 0, barW);
            s.Fill(cx, y, blocks, '█', Style.BarKey);
            s.Fill(cx + blocks, y, barW - blocks, '░', Style.Track);
            cx += barW + 1;

            s.PutAligned(cx, countW, y, StatsText.Number(kv.Value), Style.Accent, true);
        }

        RenderFooter(s, m, keyboardView: true, extraKey: "↑/↓", extraLabel: "翻页");
        return new TuiRenderInfo(false, perPage, pages, page);
    }

    // ================================================================== footer

    private static (string Label, Style Style) AutoStartHint(TuiModel m)
    {
        if (!m.AutoStartEnabled) return ("开机自启:关", Style.Dim);
        if (m.AutoStartMatches) return ("开机自启:开", Style.Green);
        return ("开机自启:其他", Style.Yellow);
    }

    private static void RenderFooter(Screen s, TuiModel m, bool keyboardView, string? extraKey = null, string? extraLabel = null)
    {
        int w = s.Width;
        int h = s.Height;
        int hintY = h - 2;
        int infoY = h - 1;

        // Right side of the shortcut row: current clock on today's view; when browsing a
        // historical date, show that selected date ("yyyy-MM-dd 周X · 历史") in the same slot.
        bool historyView = m.SelectedDate != m.Today;
        int rightX;
        if (historyView)
        {
            string datePart = m.SelectedDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                              + " " + StatsText.Weekday(m.SelectedDate.ToDateTime(TimeOnly.MinValue));
            string suffix = " · 历史";
            int rightW = Screen.DisplayWidth(datePart) + Screen.DisplayWidth(suffix);
            rightX = Math.Max(2, w - 4 - rightW);
            int rx = s.Put(rightX, hintY, datePart, Style.Yellow);
            s.Put(rx, hintY, suffix, Style.Dim);
        }
        else
        {
            string clock = $"{m.Now:yyyy-MM-dd} {StatsText.Weekday(m.Now)} {m.Now:HH:mm:ss}";
            int clockW = Screen.DisplayWidth(clock);
            rightX = Math.Max(2, w - 4 - clockW);
            s.Put(rightX, hintY, clock, Style.Accent);
        }

        if (m.Interactive)
        {
            int limit = rightX - 2;
            if (limit > 4)
            {
                var autoHint = AutoStartHint(m);
                if (keyboardView)
                {
                    var full = new (string Key, string Label, Style? LabelStyle, Style? KeyStyle)[]
                    {
                        ("Q", "退出", null, null),
                        ("←/→", "日期", null, null),
                        ("Tab", "返回总览", null, null),
                        (extraKey ?? "", extraLabel ?? "", null, null),
                        ("A", autoHint.Label, autoHint.Style, autoHint.Style),
                        ("E", "导出", null, null),
                        ("O", "打开目录", null, null),
                        ("T", "今天", null, null),
                    };
                    var compact = new (string Key, string Label, Style? LabelStyle, Style? KeyStyle)[]
                    {
                        ("Q", "退出", null, null),
                        ("←/→", "日期", null, null),
                        ("Tab", "返回", null, null),
                        (extraKey ?? "", extraLabel ?? "", null, null),
                        ("A", autoHint.Label, autoHint.Style, autoHint.Style),
                        ("E", "导出", null, null),
                        ("O", "目录", null, null),
                    };
                    DrawResponsiveHints(s, hintY, limit, full, compact);
                }
                else
                {
                    var full = new (string Key, string Label, Style? LabelStyle, Style? KeyStyle)[]
                    {
                        ("Q", "退出", null, null),
                        ("←/→", "日期", null, null),
                        ("Tab", "全部按键", null, null),
                        ("A", autoHint.Label, autoHint.Style, autoHint.Style),
                        ("E", "导出", null, null),
                        ("R", "刷新", null, null),
                        ("O", "打开目录", null, null),
                        ("T", "今天", null, null),
                    };
                    var compact = new (string Key, string Label, Style? LabelStyle, Style? KeyStyle)[]
                    {
                        ("Q", "退出", null, null),
                        ("←/→", "日期", null, null),
                        ("Tab", "明细", null, null),
                        ("A", autoHint.Label, autoHint.Style, autoHint.Style),
                        ("E", "导出", null, null),
                        ("O", "目录", null, null),
                        ("T", "今天", null, null),
                    };
                    DrawResponsiveHints(s, hintY, limit, full, compact);
                }
            }
        }

        if (!string.IsNullOrEmpty(m.Toast))
        {
            Style toastStyle = m.ToastError ? Style.Red : Style.Green;
            s.PutAligned(2, w - 4, infoY, " " + m.Toast, toastStyle, false);
        }
        else if (m.StatsError != null)
        {
            s.Put(2, infoY, " ! 数据读取失败", Style.Red);
        }
    }

    private static int HintsWidth((string Key, string Label, Style? LabelStyle, Style? KeyStyle)[] hints, int gap)
    {
        int total = 0;
        int count = 0;
        foreach (var h in hints)
        {
            if (string.IsNullOrEmpty(h.Key)) continue;
            if (count > 0) total += gap;
            total += Screen.DisplayWidth(h.Key) + 1 + Screen.DisplayWidth(h.Label);
            count++;
        }
        return total;
    }

    private static void DrawResponsiveHints(Screen s, int y, int limit, params (string Key, string Label, Style? LabelStyle, Style? KeyStyle)[][] variants)
    {
        const int startX = 2;
        const int gap = 2;
        var chosen = variants[^1];
        foreach (var v in variants)
        {
            if (startX + HintsWidth(v, gap) <= limit) { chosen = v; break; }
        }

        int x = startX;
        foreach (var h in chosen)
        {
            if (string.IsNullOrEmpty(h.Key)) continue;
            int tw = Screen.DisplayWidth(h.Key) + 1 + Screen.DisplayWidth(h.Label);
            if (x + tw > limit) break;
            x = s.Put(x, y, h.Key, h.KeyStyle ?? Style.KeyHint);
            if (!string.IsNullOrEmpty(h.Label)) x = s.Put(x + 1, y, h.Label, h.LabelStyle ?? Style.Dim);
            x += gap;
        }
    }

    // ================================================================== helpers

    public static List<KeyValuePair<string, int>> SortedKeys(DailyStats stats)
    {
        var list = new List<KeyValuePair<string, int>>(stats.Keyboard.Count);
        foreach (var pair in stats.Keyboard)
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

    private static int CountPositive(Dictionary<string, int> map)
    {
        int n = 0;
        foreach (var pair in map)
        {
            if (pair.Value > 0) n++;
        }
        return n;
    }
}