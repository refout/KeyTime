using System.Text;

namespace KeyMouseStats.Tui;

public enum Style : byte
{
    Default = 0,
    Border,
    Title,
    Accent,
    Green,
    Yellow,
    Red,
    Magenta,
    Dim,
    Bold,
    BarKey,
    BarMouse,
    BarWheel,
    BarTime,
    Track,
    BadgeOn,
    BadgeOff,
    BadgeWarn,
    BadgeInfo,
    KeyHint,
    White,
}

/// <summary>Small character-cell canvas with CJK double-width handling and 256-color ANSI output.</summary>
public sealed class Screen
{
    private readonly struct Cell
    {
        public readonly char Ch;
        public readonly byte Width; // 1 = normal, 2 = wide head, 0 = wide tail
        public readonly Style Style;

        public Cell(char ch, byte width, Style style)
        {
            Ch = ch;
            Width = width;
            Style = style;
        }
    }

    private static readonly string[] AnsiCodes =
    {
        "\x1b[0m",               // Default
        "\x1b[0;38;5;240m",      // Border
        "\x1b[0;1;38;5;51m",     // Title
        "\x1b[0;38;5;45m",       // Accent
        "\x1b[0;38;5;48m",       // Green
        "\x1b[0;38;5;220m",      // Yellow
        "\x1b[0;38;5;203m",      // Red
        "\x1b[0;38;5;213m",      // Magenta
        "\x1b[0;38;5;244m",      // Dim
        "\x1b[0;1;38;5;231m",    // Bold
        "\x1b[0;38;5;45m",       // BarKey
        "\x1b[0;38;5;213m",      // BarMouse
        "\x1b[0;38;5;220m",      // BarWheel
        "\x1b[0;38;5;48m",       // BarTime
        "\x1b[0;38;5;238m",      // Track
        "\x1b[0;1;30;48;5;48m",  // BadgeOn
        "\x1b[0;38;5;250;48;5;238m", // BadgeOff
        "\x1b[0;1;30;48;5;220m", // BadgeWarn
        "\x1b[0;1;30;48;5;45m",  // BadgeInfo
        "\x1b[0;1;38;5;45m",     // KeyHint
        "\x1b[0;38;5;255m",      // White
    };

    private readonly Cell[,] _cells;

    public int Width { get; }
    public int Height { get; }

    public Screen(int width, int height)
    {
        Width = Math.Clamp(width, 1, 400);
        Height = Math.Clamp(height, 1, 160);
        _cells = new Cell[Height, Width];
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                _cells[y, x] = new Cell(' ', 1, Style.Default);
            }
        }
    }

    public void Clear(Style style = Style.Default)
    {
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
            {
                _cells[y, x] = new Cell(' ', 1, style);
            }
        }
    }

    private void SetCell(int x, int y, char ch, byte width, Style style)
    {
        if (x < 0 || x >= Width || y < 0 || y >= Height) return;

        // If we are overwriting half of an existing wide glyph, blank its other half.
        if (_cells[y, x].Width == 0 && x > 0)
        {
            _cells[y, x - 1] = new Cell(' ', 1, _cells[y, x - 1].Style);
        }
        else if (_cells[y, x].Width == 2 && x + 1 < Width)
        {
            _cells[y, x + 1] = new Cell(' ', 1, _cells[y, x + 1].Style);
        }

        if (width == 2)
        {
            if (x + 1 >= Width)
            {
                _cells[y, x] = new Cell(' ', 1, style);
                return;
            }
            if (_cells[y, x + 1].Width == 2 && x + 2 < Width)
            {
                _cells[y, x + 2] = new Cell(' ', 1, _cells[y, x + 2].Style);
            }
        }

        _cells[y, x] = new Cell(ch, width, style);
        if (width == 2)
        {
            _cells[y, x + 1] = new Cell('\0', 0, style);
        }
    }

    /// <summary>Writes text at (x, y), clipped to the screen. Returns the x position after the text.</summary>
    public int Put(int x, int y, string text, Style style = Style.Default)
    {
        if (y < 0 || y >= Height) return x;
        int cx = x;
        foreach (char ch in text)
        {
            int w = CharWidth(ch);
            if (w == 0) continue;
            if (cx >= Width) break;
            if (cx < 0)
            {
                cx += w;
                continue;
            }
            SetCell(cx, y, ch, (byte)w, style);
            cx += w;
        }
        return cx;
    }

    public void Fill(int x, int y, int width, char ch, Style style = Style.Default)
    {
        if (y < 0 || y >= Height || width <= 0) return;
        for (int i = 0; i < width; i++)
        {
            SetCell(x + i, y, ch, 1, style);
        }
    }

    public int PutAligned(int x, int width, int y, string text, Style style, bool right)
    {
        if (width <= 0) return x;
        string clipped = Truncate(text, width);
        int w = DisplayWidth(clipped);
        int tx = right ? x + Math.Max(0, width - w) : x;
        return Put(tx, y, clipped, style);
    }

    public void Box(int x, int y, int w, int h, string? title = null, Style titleStyle = Style.Title, Style borderStyle = Style.Border)
    {
        if (w < 2 || h < 2) return;
        if (w == 2)
        {
            Put(x, y, "┌┐", borderStyle);
            Put(x, y + h - 1, "└┘", borderStyle);
            for (int row = 1; row < h - 1; row++) Put(x, y + row, "││", borderStyle);
            return;
        }

        Fill(x + 1, y, w - 2, '─', borderStyle);
        Fill(x + 1, y + h - 1, w - 2, '─', borderStyle);
        Put(x, y, "┌", borderStyle);
        Put(x + w - 1, y, "┐", borderStyle);
        Put(x, y + h - 1, "└", borderStyle);
        Put(x + w - 1, y + h - 1, "┘", borderStyle);

        for (int row = 1; row < h - 1; row++)
        {
            Put(x, y + row, "│", borderStyle);
            Put(x + w - 1, y + row, "│", borderStyle);
        }

        if (!string.IsNullOrEmpty(title) && w >= 8)
        {
            int maxTitle = w - 7;
            string t = Truncate(title, maxTitle);
            int tw = DisplayWidth(t);
            if (tw > 0)
            {
                Put(x + 2, y, " " + t + " ", titleStyle);
                Put(x + 3 + tw, y, " ", titleStyle);
                // Re-assert the trailing border segments in case the title touched them.
                int tailStart = x + 3 + tw + 1;
                if (tailStart <= x + w - 2)
                {
                    Fill(tailStart, y, x + w - 1 - tailStart, '─', borderStyle);
                }
                Put(x + w - 1, y, "┐", borderStyle);
            }
        }
    }

    public void Separator(int y, Style borderStyle = Style.Border)
    {
        if (y < 0 || y >= Height) return;
        Put(0, y, "├", borderStyle);
        Fill(1, y, Width - 2, '─', borderStyle);
        Put(Width - 1, y, "┤", borderStyle);
    }

    public string[] ToPlainLines()
    {
        var lines = new string[Height];
        var sb = new StringBuilder(Width);
        for (int y = 0; y < Height; y++)
        {
            sb.Clear();
            for (int x = 0; x < Width; x++)
            {
                var c = _cells[y, x];
                if (c.Width == 0) continue;
                sb.Append(c.Ch);
            }
            lines[y] = sb.ToString().TrimEnd();
        }
        return lines;
    }

    /// <summary>Full-frame ANSI output using absolute cursor positioning (safe on the last terminal row).</summary>
    public string ToAnsiFrame(StringBuilder sb)
    {
        sb.Clear();
        for (int y = 0; y < Height; y++)
        {
            sb.Append("\x1b[").Append(y + 1).Append(";1H");

            // Skip trailing default-styled blanks and clear the rest with EL. Writing a blank
            // across the final cell of the last row can leave conhost in pending-wrap state and
            // scroll the viewport by a line, which clips the top border/title row.
            int last = Width - 1;
            while (last >= 0)
            {
                var c = _cells[y, last];
                if (c.Width == 0)
                {
                    last--;
                    continue;
                }
                if (c.Ch == ' ' && c.Style == Style.Default) last--;
                else break;
            }

            Style current = (Style)255;
            int x = 0;
            while (x <= last)
            {
                var c = _cells[y, x];
                if (c.Width == 0)
                {
                    x++;
                    continue;
                }
                if (c.Style != current)
                {
                    sb.Append(AnsiCodes[(int)c.Style]);
                    current = c.Style;
                }
                sb.Append(c.Ch);
                x += c.Width;
            }
            if (current != Style.Default) sb.Append("\x1b[0m");
            sb.Append("\x1b[K");
        }
        return sb.ToString();
    }

    public static int CharWidth(char c)
    {
        if (c == '\0' || c < 0x20 || c == 0x7F) return 0;
        if (c < 0x7F) return 1;
        if (c >= 0x1100 &&
            (c <= 0x115F ||
             (c >= 0x2E80 && c <= 0x303E) ||
             (c >= 0x3041 && c <= 0x33FF) ||
             (c >= 0x3400 && c <= 0x4DBF) ||
             (c >= 0x4E00 && c <= 0x9FFF) ||
             (c >= 0xA000 && c <= 0xA4CF) ||
             (c >= 0xAC00 && c <= 0xD7A3) ||
             (c >= 0xF900 && c <= 0xFAFF) ||
             (c >= 0xFE10 && c <= 0xFE19) ||
             (c >= 0xFE30 && c <= 0xFE6F) ||
             (c >= 0xFF00 && c <= 0xFF60) ||
             (c >= 0xFFE0 && c <= 0xFFE6)))
        {
            return 2;
        }
        return 1;
    }

    public static int DisplayWidth(string text)
    {
        int width = 0;
        foreach (char ch in text) width += CharWidth(ch);
        return width;
    }

    public static string Truncate(string text, int maxWidth)
    {
        if (maxWidth <= 0) return "";
        if (DisplayWidth(text) <= maxWidth) return text;
        if (maxWidth == 1) return "…";

        var sb = new StringBuilder();
        int used = 0;
        foreach (char ch in text)
        {
            int w = CharWidth(ch);
            if (w == 0) continue;
            if (used + w > maxWidth - 1) break;
            sb.Append(ch);
            used += w;
        }
        sb.Append('…');
        return sb.ToString();
    }
}