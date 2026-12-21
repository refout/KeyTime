namespace KeyMouseStats.Core;

/// <summary>Maps Windows virtual-key codes (+ extended flag / scan code) to stable readable key names.</summary>
public static class KeyNames
{
    private static readonly string[] MouseButtons = ["Left", "Right", "Middle", "X1", "X2"];
    private static readonly string[] WheelDirections = ["Up", "Down", "Left", "Right"];

    public static IReadOnlyList<string> MouseButtonKeys => MouseButtons;
    public static IReadOnlyList<string> WheelKeys => WheelDirections;

    public static string MouseButtonLabel(string name) => name switch
    {
        "Left" => "左键",
        "Right" => "右键",
        "Middle" => "中键",
        "X1" => "侧键1",
        "X2" => "侧键2",
        _ => name,
    };

    public static string WheelLabel(string name) => name switch
    {
        "Up" => "上滚",
        "Down" => "下滚",
        "Left" => "左滚",
        "Right" => "右滚",
        _ => name,
    };

    public static string FromVirtualKey(uint vk, uint scanCode, uint flags)
    {
        bool extended = (flags & 0x01) != 0; // LLKHF_EXTENDED

        if (vk is >= 0x41 and <= 0x5A) return ((char)('A' + (vk - 0x41))).ToString();
        if (vk is >= 0x30 and <= 0x39) return ((char)('0' + (vk - 0x30))).ToString();
        if (vk is >= 0x70 and <= 0x87) return "F" + (vk - 0x70 + 1);

        switch (vk)
        {
            case 0x08: return "Backspace";
            case 0x09: return "Tab";
            case 0x0C: return extended ? "Clear" : "Num5";
            case 0x0D: return extended ? "NumEnter" : "Enter";
            case 0x10: return scanCode == 0x36 ? "RightShift" : "LeftShift";
            case 0x11: return extended ? "RightCtrl" : "LeftCtrl";
            case 0x12: return extended ? "RightAlt" : "LeftAlt";
            case 0x13: return "Pause";
            case 0x14: return "CapsLock";
            case 0x1B: return "Esc";
            case 0x20: return "Space";
            case 0x21: return extended ? "PageUp" : "Num9";
            case 0x22: return extended ? "PageDown" : "Num3";
            case 0x23: return extended ? "End" : "Num1";
            case 0x24: return extended ? "Home" : "Num7";
            case 0x25: return "Left";
            case 0x26: return "Up";
            case 0x27: return "Right";
            case 0x28: return "Down";
            case 0x2C: return "PrintScreen";
            case 0x2D: return extended ? "Insert" : "Num0";
            case 0x2E: return extended ? "Delete" : "NumDecimal";
            case 0x5B: return "LeftWin";
            case 0x5C: return "RightWin";
            case 0x5D: return "Menu";
            case 0x6A: return "NumMultiply";
            case 0x6B: return "NumAdd";
            case 0x6C: return "NumSeparator";
            case 0x6D: return "NumSubtract";
            case 0x6E: return "NumDecimal";
            case 0x6F: return "NumDivide";
            case 0x90: return "NumLock";
            case 0x91: return "ScrollLock";
            case 0xA0: return "LeftShift";
            case 0xA1: return "RightShift";
            case 0xA2: return "LeftCtrl";
            case 0xA3: return "RightCtrl";
            case 0xA4: return "LeftAlt";
            case 0xA5: return "RightAlt";
            case 0xA6: return "BrowserBack";
            case 0xA7: return "BrowserForward";
            case 0xA8: return "BrowserRefresh";
            case 0xA9: return "BrowserStop";
            case 0xAA: return "BrowserSearch";
            case 0xAB: return "BrowserFavorites";
            case 0xAC: return "BrowserHome";
            case 0xAD: return "VolMute";
            case 0xAE: return "VolDown";
            case 0xAF: return "VolUp";
            case 0xB0: return "MediaNext";
            case 0xB1: return "MediaPrev";
            case 0xB2: return "MediaStop";
            case 0xB3: return "MediaPlay";
            case 0xB4: return "LaunchMail";
            case 0xB5: return "LaunchMedia";
            case 0xB6: return "LaunchApp1";
            case 0xB7: return "LaunchApp2";
            case 0xBA: return ";";
            case 0xBB: return "=";
            case 0xBC: return ",";
            case 0xBD: return "-";
            case 0xBE: return ".";
            case 0xBF: return "/";
            case 0xC0: return "`";
            case 0xDB: return "[";
            case 0xDC: return "\\";
            case 0xDD: return "]";
            case 0xDE: return "'";
            case 0xDF: return "OEM8";
            case 0xE2: return "OEM102";
            case 0xE5: return "ProcessKey";
            case 0xF6: return "Attn";
            case 0xF7: return "CrSel";
            case 0xF8: return "ExSel";
            case 0xF9: return "ErEOF";
            case 0xFA: return "Play";
            case 0xFB: return "Zoom";
            case 0xFC: return "NoName";
            case 0xFD: return "PA1";
            case 0xFE: return "OemClear";
        }

        if (vk is >= 0x60 and <= 0x69) return "Num" + (vk - 0x60);
        return $"VK_{vk:X2}";
    }
}