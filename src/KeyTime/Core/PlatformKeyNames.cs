namespace KeyTime.Core;

/// <summary>Maps Linux evdev key codes (linux/input-event-codes.h) to KeyTime key names.</summary>
public static class LinuxKeyNames
{
    public static string FromCode(ushort code) => code switch
    {
        1 => "Esc",
        2 => "1", 3 => "2", 4 => "3", 5 => "4", 6 => "5", 7 => "6", 8 => "7", 9 => "8", 10 => "9", 11 => "0",
        12 => "-", 13 => "=",
        14 => "Backspace", 15 => "Tab",
        16 => "Q", 17 => "W", 18 => "E", 19 => "R", 20 => "T", 21 => "Y", 22 => "U", 23 => "I", 24 => "O", 25 => "P",
        26 => "[", 27 => "]",
        28 => "Enter",
        29 => "LeftCtrl",
        30 => "A", 31 => "S", 32 => "D", 33 => "F", 34 => "G", 35 => "H", 36 => "J", 37 => "K", 38 => "L",
        39 => ";", 40 => "'", 41 => "`",
        42 => "LeftShift", 43 => "\\",
        44 => "Z", 45 => "X", 46 => "C", 47 => "V", 48 => "B", 49 => "N", 50 => "M",
        51 => ",", 52 => ".", 53 => "/",
        54 => "RightShift",
        55 => "NumMultiply",
        56 => "LeftAlt",
        57 => "Space", 58 => "CapsLock",
        59 => "F1", 60 => "F2", 61 => "F3", 62 => "F4", 63 => "F5", 64 => "F6", 65 => "F7", 66 => "F8", 67 => "F9", 68 => "F10",
        69 => "NumLock", 70 => "ScrollLock",
        71 => "Num7", 72 => "Num8", 73 => "Num9", 74 => "NumSubtract",
        75 => "Num4", 76 => "Num5", 77 => "Num6", 78 => "NumAdd",
        79 => "Num1", 80 => "Num2", 81 => "Num3", 82 => "Num0", 83 => "NumDecimal",
        87 => "F11", 88 => "F12",
        96 => "NumEnter", 97 => "RightCtrl", 98 => "NumDivide",
        99 => "PrintScreen", 100 => "RightAlt",
        102 => "Home", 103 => "Up", 104 => "PageUp", 105 => "Left", 106 => "Right",
        107 => "End", 108 => "Down", 109 => "PageDown", 110 => "Insert", 111 => "Delete",
        113 => "VolMute", 114 => "VolDown", 115 => "VolUp",
        116 => "MediaPlay", 117 => "MediaStop", 118 => "MediaPrev", 119 => "MediaNext",
        125 => "LeftWin", 126 => "RightWin", 127 => "Menu",
        163 => "MediaNext", 164 => "MediaPlay", 165 => "MediaPrev", 166 => "MediaStop",
        172 => "BrowserHome", 173 => "BrowserRefresh", 174 => "BrowserStop",
        217 => "BrowserSearch", 226 => "BrowserFavorites", 158 => "BrowserBack", 159 => "BrowserForward",
        _ => $"KEY_{code}",
    };
}

/// <summary>Maps macOS virtual key codes (Carbon HIToolbox Events.h) to KeyTime key names.</summary>
public static class MacKeyNames
{
    public static string FromKeyCode(long code) => code switch
    {
        0 => "A", 1 => "S", 2 => "D", 3 => "F", 4 => "H", 5 => "G", 6 => "Z", 7 => "X", 8 => "C", 9 => "V",
        11 => "B", 12 => "Q", 13 => "W", 14 => "E", 15 => "R", 16 => "Y", 17 => "T",
        18 => "1", 19 => "2", 20 => "3", 21 => "4", 22 => "6", 23 => "5", 24 => "=", 25 => "9", 26 => "7",
        27 => "-", 28 => "8", 29 => "0", 30 => "]", 31 => "O", 32 => "U", 33 => "[", 34 => "I", 35 => "P",
        36 => "Enter", 37 => "L", 38 => "J", 39 => "'", 40 => "K", 41 => ";", 42 => "\\", 43 => ",", 44 => "/",
        45 => "N", 46 => "M", 47 => ".", 48 => "Tab", 49 => "Space", 50 => "`", 51 => "Backspace",
        53 => "Esc",
        54 => "RightWin", 55 => "LeftWin", 56 => "LeftShift", 57 => "CapsLock", 58 => "LeftAlt",
        59 => "LeftCtrl", 60 => "RightShift", 61 => "RightAlt", 62 => "RightCtrl", 63 => "RightWin",
        64 => "F17", 65 => "NumDecimal", 67 => "NumMultiply", 69 => "NumAdd", 71 => "NumClear",
        75 => "NumDivide", 76 => "NumEnter", 78 => "NumSubtract", 79 => "F18", 80 => "F19", 81 => "Num=",
        82 => "Num0", 83 => "Num1", 84 => "Num2", 85 => "Num3", 86 => "Num4", 87 => "Num5", 88 => "Num6",
        89 => "Num7", 90 => "Num8", 91 => "Num9",
        96 => "F5", 97 => "F6", 98 => "F7", 99 => "F3", 100 => "F8", 101 => "F9", 103 => "F11",
        105 => "F13", 106 => "F16", 107 => "F14", 109 => "F10", 111 => "F12", 113 => "F15",
        114 => "Help", 115 => "Home", 116 => "PageUp", 117 => "Delete", 118 => "F4", 119 => "End", 120 => "F2",
        121 => "PageDown", 122 => "F1", 123 => "Left", 124 => "Right", 125 => "Down", 126 => "Up",
        _ => $"MAC_{code}",
    };
}