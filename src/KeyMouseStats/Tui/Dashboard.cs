using System.Globalization;
using KeyMouseStats.Core;

namespace KeyMouseStats.Tui;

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
    public string DataFilePath { get; set; } = "";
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
        int k = h - 2 - (12 + cardH);
        int frameH = 12 + cardH + k; // bottom border is at h - 3
        int innerW = w - 4;
        int leftW = (int)(innerW * 0.52);
        int sepX = 2 + leftW + 1;
        int rightX = sepX + 2;
        int rightW = (w - 2) - rightX;

        s.Clear();
        s.Box(0, 0, w, frameH, title: null, borderStyle: Style.Border);
        RenderFrameTitle(s);
        RenderHeader(s, m);
        s.Separator(3);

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
                emptySub ?? $"点亮 {StatsText.Duration(stats.ScreenOnSeconds)}·活跃 {activePct:F0}%"),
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
                RenderCard(s, x, 4, cw, cards[i]);
                x += cw + gap;
            }
        }
        else
        {
            int gap = 1;
            int cardW = (innerW - gap) / 2;
            int rem = innerW - (cardW * 2 + gap);
            RenderCard(s, 2, 4, cardW + rem, cards[0]);
            RenderCard(s, 2 + cardW + rem + gap, 4, cardW, cards[1]);
            RenderCard(s, 2, 8, cardW + rem, cards[2]);
            RenderCard(s, 2 + cardW + rem + gap, 8, cardW, cards[3]);
        }

        int divider1 = 4 + cardH;
        s.Separator(divider1);
        int secHeaderY = divider1 + 1;
        int contentY = secHeaderY + 1;

        // Vertical split between left and right columns.
        for (int y = secHeaderY; y <= contentY + k + 4; y++)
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

        int divider2 = contentY + k;
        s.Separator(divider2);
        int timeHeaderY = divider2 + 1;
        RenderTimeBlock(s, m, 2, leftW, rightX, rightW, sepX, timeHeaderY);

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
            // Color the trailing unit ("次", "格") dimmer when it fits.
            int unitStart = vx - 3; // " 次" / " 格" is one space + one double-width glyph
            if (unitStart > x + 2)
            {
                s.Put(unitStart, y + 1, card.Value[^2..], Style.Dim);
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

            if (rows >= 12)
            {
                s.PutAligned(x, width, y + 10, $"合计 点击 {StatsText.Number(totalMouse)} · 滚轮 {StatsText.Number(totalWheel)}",
                    Style.Dim, false);
                s.PutAligned(x, width, y + 11, "Tab 查看全部按键明细", Style.Dim, false);
            }
            else if (rows == 11)
            {
                s.PutAligned(x, width, y + 10, "Tab 查看全部按键明细", Style.Dim, false);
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
            cx = s.Put(cx, hy, StatsText.Number(DailyStats.Get(stats.Wheel, "Right")), Style.Yellow);
            if (rows >= 9)
            {
                s.PutAligned(x, width, y + 8, "Tab 查看全部按键明细", Style.Dim, false);
            }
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

    private static void RenderTimeBlock(Screen s, TuiModel m, int leftX, int leftW, int rightX, int rightW, int sepX, int headerY)
    {
        var stats = m.Stats;
        s.Put(leftX, headerY, " 时长统计", Style.Title);
        s.Put(rightX, headerY, " 屏幕常亮", Style.Title);

        double activePct = stats.ScreenOnSeconds > 0 ? Math.Clamp(stats.ActiveSeconds * 100.0 / stats.ScreenOnSeconds, 0, 100) : 0;
        int y1 = headerY + 1;
        int y2 = headerY + 2;
        int y3 = headerY + 3;

        // Left column: screen / active / idle / locked time.
        int cx = leftX;
        cx = s.Put(cx, y1, " 屏幕点亮 ", Style.Dim);
        cx = s.Put(cx, y1, StatsText.Duration(stats.ScreenOnSeconds), Style.White);
        cx = s.Put(cx, y1, "   活跃 ", Style.Dim);
        cx = s.Put(cx, y1, StatsText.Duration(stats.ActiveSeconds), Style.Green);
        s.Put(cx, y1, string.Create(CultureInfo.InvariantCulture, $" ({activePct:F0}%)"), Style.Dim);

        cx = leftX;
        cx = s.Put(cx, y2, " 空闲 ", Style.Dim);
        cx = s.Put(cx, y2, StatsText.Duration(stats.IdleSeconds), Style.White);
        cx = s.Put(cx, y2, "   锁屏/离开 ", Style.Dim);
        cx = s.Put(cx, y2, StatsText.Duration(stats.LockedSeconds), Style.White);
        if (stats.ScreenOffSeconds > 0 && cx + 8 < leftX + leftW)
        {
            cx = s.Put(cx, y2, "   熄屏 ", Style.Dim);
            s.Put(cx, y2, StatsText.Duration(stats.ScreenOffSeconds), Style.White);
        }

        int barW = Math.Max(4, leftW - 16);
        int blocks = (int)Math.Round(activePct * barW / 100.0);
        blocks = Math.Clamp(blocks, 0, barW);
        cx = s.Put(leftX, y3, " 活跃率 ", Style.Dim);
        s.Fill(cx, y3, blocks, '█', Style.BarTime);
        s.Fill(cx + blocks, y3, barW - blocks, '░', Style.Track);
        s.Put(cx + barW + 1, y3, string.Create(CultureInfo.InvariantCulture, $"{activePct,3:F0}%"), Style.Green);

        // Right column: keep-awake state.
        KeepAwakeInfo info = m.Daemon?.KeepAwake ?? new KeepAwakeInfo(KeepAwakeMode.Off, 0, KeepAwakeMode.Timed, 1800);
        if (m.Daemon == null)
        {
            info = new KeepAwakeInfo(KeepAwakeMode.Off, 0, KeepAwakeMode.Timed, 1800);
        }

        int rx = rightX;
        rx = s.Put(rx, y1, " 状态 ", Style.Dim);
        if (!info.IsActive)
        {
            rx = s.Put(rx, y1, " 关闭 ", Style.BadgeOff);
            s.Put(rx + 1, y1, "未阻止息屏 / 睡眠", Style.Dim);
        }
        else if (info.IsTimed)
        {
            rx = s.Put(rx, y1, " 限时 ", Style.BadgeWarn);
            s.Put(rx + 1, y1, "剩余 ", Style.Dim);
            s.Put(rx + 6, y1, StatsText.Clock(info.RemainingSeconds), Style.Yellow);
        }
        else
        {
            rx = s.Put(rx, y1, " 常开 ", Style.BadgeOn);
            s.Put(rx + 1, y1, "持续阻止息屏与睡眠", Style.Green);
        }

        string line2;
        if (m.Daemon == null)
        {
            line2 = $"今日常亮累计 {StatsText.Duration(stats.KeepAwakeSeconds)} · 后台未运行";
        }
        else if (info.IsTimed)
        {
            string until = DateTime.Now.AddSeconds(info.RemainingSeconds).ToString("HH:mm", CultureInfo.InvariantCulture);
            line2 = $"至 {until} · 今日常亮累计 {StatsText.Duration(stats.KeepAwakeSeconds)}";
        }
        else if (info.Mode == KeepAwakeMode.On)
        {
            line2 = $"今日常亮累计 {StatsText.Duration(stats.KeepAwakeSeconds)} · 按 K 关闭";
        }
        else
        {
            line2 = $"今日常亮累计 {StatsText.Duration(stats.KeepAwakeSeconds)} · 按 K 开启";
        }
        s.PutAligned(rightX, rightW, y2, " " + line2, Style.Dim, false);

        string hint = info.IsActive
            ? $" 按 K 切换 → {info.NextLabel}"
            : " K 切换：关 / 30分 / 1时 / 2时 / 常开";
        s.PutAligned(rightX, rightW, y3, hint, Style.Dim, false);
    }

    // ================================================================== keyboard detail view

    private static TuiRenderInfo RenderKeyboardView(Screen s, TuiModel m)
    {
        int w = s.Width;
        int h = s.Height;
        int frameH = h - 2;

        s.Clear();
        s.Box(0, 0, w, frameH, title: null, borderStyle: Style.Border);
        RenderFrameTitle(s);
        RenderHeader(s, m);
        s.Separator(3);

        var sorted = SortedKeys(m.Stats);
        int totalKeys = (int)Math.Min(int.MaxValue, m.Stats.TotalKeyPresses);
        int cols = w >= 116 ? 3 : 2;
        int gap = 2;
        int innerW = w - 4;
        int colW = (innerW - gap * (cols - 1)) / cols;
        int rowsAvailable = (h - 4) - 6 + 1; // content rows 6 .. h-4
        int perPage = Math.Max(1, cols * rowsAvailable);
        int pages = Math.Max(1, (sorted.Count + perPage - 1) / perPage);
        int page = Math.Clamp(m.KeyPage, 0, pages - 1);

        int lx = 2;
        int lxAfter = s.Put(lx, 4, " 键盘按键明细", Style.Title);
        s.Put(lxAfter, 4, $"  共 {sorted.Count} 种 · 总计 {StatsText.Number(totalKeys)} 次", Style.Dim);
        string pageText = sorted.Count == 0 ? "暂无记录" : $"第 {page + 1} / {pages} 页";
        s.PutAligned(4, w - 8, 4, pageText, Style.Accent, true);
        s.Separator(5);

        if (sorted.Count == 0)
        {
            s.Put(2, 6, " 这一天还没有键盘输入记录。", Style.Dim);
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
            int y = 6 + row;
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

    // ================================================================== header / footer

    private static void RenderFrameTitle(Screen s)
    {
        s.Put(2, 0, " KeyMouseStats ", Style.Title);
        s.Put(2 + Screen.DisplayWidth(" KeyMouseStats "), 0, "· 每日键鼠统计 ", Style.Accent);
    }

    private static void RenderHeader(Screen s, TuiModel m)
    {
        int w = s.Width;
        int rightEdge = w - 2; // exclusive

        // Row 1: collector state (left) + current clock (right).
        string clock = $"{m.Now:yyyy-MM-dd} {StatsText.Weekday(m.Now)} {m.Now:HH:mm:ss}";
        int clockW = Screen.DisplayWidth(clock);
        int clockX = rightEdge - clockW;
        s.Put(clockX, 1, clock, Style.Accent);

        int x = 2;
        if (m.Daemon != null && m.Daemon.Running)
        {
            x = s.Put(x, 1, " ● 后台采集中 ", Style.BadgeOn);
            x = s.Put(x + 1, 1, $"PID {m.Daemon.Pid}", Style.Dim);
            x = s.Put(x, 1, " · ", Style.Dim);
            if (m.StatsError != null)
            {
                x = s.Put(x, 1, "数据读取失败", Style.Red);
            }
            else if (m.StatsMtime.HasValue)
            {
                bool isToday = m.SelectedDate == m.Today && m.Daemon.Today == m.Stats.Date;
                string age = isToday
                    ? "保存于 " + StatsText.RelTime(m.StatsMtime.Value, m.Now)
                    : "最后记录 " + m.StatsMtime.Value.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
                x = s.Put(x, 1, age, Style.Dim);
            }
            else
            {
                x = s.Put(x, 1, m.SelectedDate == m.Today ? "等待首次保存" : "该日暂无记录", Style.Dim);
            }
        }
        else
        {
            x = s.Put(x, 1, " ○ 未运行 ", Style.BadgeWarn);
            x = s.Put(x + 1, 1, "后台采集未启动", Style.Dim);
            s.Put(x, 1, " · 按 R 启动", Style.Yellow);
        }

        // Row 2: selected date (left) + autostart state (right).
        string autoLabel;
        Style autoStyle;
        if (m.AutoStartEnabled && m.AutoStartMatches)
        {
            autoLabel = "已开启";
            autoStyle = Style.Green;
        }
        else if (m.AutoStartEnabled)
        {
            autoLabel = "已开启（其他路径）";
            autoStyle = Style.Yellow;
        }
        else
        {
            autoLabel = "未开启";
            autoStyle = Style.Dim;
        }

        string prefix = "开机自启 ";
        int autoW = Screen.DisplayWidth(prefix) + Screen.DisplayWidth(autoLabel);
        int autoX = rightEdge - autoW;
        s.Put(autoX, 2, prefix, Style.Dim);
        s.Put(autoX + Screen.DisplayWidth(prefix), 2, autoLabel, autoStyle);

        int dx = 2;
        dx = s.Put(dx, 2, " 查看 ", Style.Dim);
        bool isTodaySelected = m.SelectedDate == m.Today;
        string dateLabel = StatsText.HumanDate(m.SelectedDate);
        dx = s.Put(dx, 2, dateLabel, isTodaySelected ? Style.White : Style.Yellow);
        dx = s.Put(dx, 2, isTodaySelected ? " · 今天" : " · 历史", isTodaySelected ? Style.Green : Style.Dim);
        if (!m.FollowToday)
        {
            dx = s.Put(dx, 2, "  [T] 回到今天", Style.Dim);
        }
        if (m.StatsError != null && dx + 8 < autoX)
        {
            s.Put(dx + 2, 2, "文件解析失败", Style.Red);
        }
    }

    private static void RenderFooter(Screen s, TuiModel m, bool keyboardView, string? extraKey = null, string? extraLabel = null)
    {
        int w = s.Width;
        int h = s.Height;
        int hintY = h - 2;
        int infoY = h - 1;

        if (m.Interactive)
        {
            int x = 2;
            int limit = w - 2;
            if (keyboardView)
            {
                x = PutHint(s, x, hintY, limit, "Q", "退出");
                x = PutHint(s, x, hintY, limit, "←/→", "日期");
                x = PutHint(s, x, hintY, limit, "Tab", "返回总览");
                if (extraKey != null) x = PutHint(s, x, hintY, limit, extraKey, extraLabel ?? "");
                x = PutHint(s, x, hintY, limit, "K", "屏幕常亮");
                x = PutHint(s, x, hintY, limit, "E", "导出");
                PutHint(s, x, hintY, limit, "T", "今天");
            }
            else
            {
                x = PutHint(s, x, hintY, limit, "Q", "退出");
                x = PutHint(s, x, hintY, limit, "←/→", "日期");
                x = PutHint(s, x, hintY, limit, "Tab", "全部按键");
                x = PutHint(s, x, hintY, limit, "K", "屏幕常亮");
                x = PutHint(s, x, hintY, limit, "A", "开机自启");
                x = PutHint(s, x, hintY, limit, "E", "导出");
                x = PutHint(s, x, hintY, limit, "R", "刷新");
                PutHint(s, x, hintY, limit, "T", "今天");
            }
        }

        if (!string.IsNullOrEmpty(m.Toast))
        {
            Style toastStyle = m.ToastError ? Style.Red : Style.Green;
            s.PutAligned(2, w - 4, infoY, " " + m.Toast, toastStyle, false);
        }
        else
        {
            int x = 2;
            x = s.Put(x, infoY, " 数据 ", Style.Dim);
            int remaining = w - 4 - (x - 2);
            string path = MiddleEllipsis(m.DataFilePath, Math.Max(10, remaining));
            s.Put(x, infoY, path, Style.Dim);
        }
    }

    private static int PutHint(Screen s, int x, int y, int limit, string key, string label)
    {
        if (string.IsNullOrEmpty(key)) return x;
        int tokenW = Screen.DisplayWidth(key) + (string.IsNullOrEmpty(label) ? 0 : 1 + Screen.DisplayWidth(label));
        if (x + tokenW > limit) return x;
        int nx = s.Put(x, y, key, Style.KeyHint);
        if (!string.IsNullOrEmpty(label))
        {
            nx = s.Put(nx + 1, y, label, Style.Dim);
        }
        return nx + 3;
    }

    private static string MiddleEllipsis(string text, int maxWidth)
    {
        if (maxWidth <= 0) return "";
        if (Screen.DisplayWidth(text) <= maxWidth) return text;
        if (maxWidth <= 3) return Screen.Truncate(text, maxWidth);

        // Keep the tail (file name), which is the informative part of a path.
        int budget = maxWidth - 3;
        var tail = new List<char>();
        int used = 0;
        for (int i = text.Length - 1; i >= 0; i--)
        {
            char c = text[i];
            int cw = Screen.CharWidth(c);
            if (used + cw > budget) break;
            tail.Add(c);
            used += cw;
        }
        tail.Reverse();
        return "..." + new string(tail.ToArray());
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