#if WINDOWS
using KeyTime.Interop;

namespace KeyTime.Core;

/// <summary>System tray icon + context menu hosted on the daemon's hidden message window.</summary>
internal sealed unsafe class TrayIcon : IDisposable
{
    private const uint TrayId = 1;
    private const uint NIM_ADD = 0x0;
    private const uint NIM_MODIFY = 0x1;
    private const uint NIM_DELETE = 0x2;
    private const uint NIF_MESSAGE = 0x1;
    private const uint NIF_ICON = 0x2;
    private const uint NIF_TIP = 0x4;
    private const uint NIF_INFO = 0x10;
    private const uint NIIF_INFO = 0x1;

    private const uint MF_STRING = 0x0;
    private const uint MF_CHECKED = 0x8;
    private const uint MF_DISABLED = 0x2;
    private const uint MF_GRAYED = 0x1;
    private const uint MF_SEPARATOR = 0x800;
    private const uint TPM_LEFTALIGN = 0x0;
    private const uint TPM_BOTTOMALIGN = 0x20;
    private const uint TPM_RIGHTBUTTON = 0x2;

    private const uint MenuOpen = 1;
    private const uint MenuExport = 2;
    private const uint MenuAutoStart = 3;
    private const uint MenuExit = 4;

    private readonly IntPtr _hwnd;
    private readonly Func<string> _getTip;
    private readonly Func<string> _getSummary;
    private readonly Action _onOpen;
    private readonly Action _onExport;
    private readonly Action _onToggleAutoStart;
    private readonly Action _onExit;

    private IntPtr _hIcon;
    private bool _ownsIcon;
    private bool _added;
    private uint _taskbarCreated;
    private string _lastTip = "";
    private long _lastTipTick;
    private long _lastOpenTick;

    public TrayIcon(
        IntPtr hwnd,
        Func<string> getTip,
        Func<string> getSummary,
        Action onOpen,
        Action onExport,
        Action onToggleAutoStart,
        Action onExit)
    {
        _hwnd = hwnd;
        _getTip = getTip;
        _getSummary = getSummary;
        _onOpen = onOpen;
        _onExport = onExport;
        _onToggleAutoStart = onToggleAutoStart;
        _onExit = onExit;
    }

    public bool Install()
    {
        _taskbarCreated = NativeMethods.RegisterWindowMessageW("TaskbarCreated");
        LoadIconFromExe();
        return AddIcon();
    }

    private void LoadIconFromExe()
    {
        string? exe = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(exe) &&
            NativeMethods.ExtractIconExW(exe, 0, out IntPtr large, out IntPtr small, 1) > 0)
        {
            if (small != IntPtr.Zero)
            {
                _hIcon = small;
                _ownsIcon = true;
                if (large != IntPtr.Zero) NativeMethods.DestroyIcon(large);
            }
            else if (large != IntPtr.Zero)
            {
                _hIcon = large;
                _ownsIcon = true;
            }
        }

        if (_hIcon == IntPtr.Zero)
        {
            _hIcon = NativeMethods.LoadIconW(IntPtr.Zero, (IntPtr)32512); // IDI_APPLICATION fallback
            _ownsIcon = false;
        }
    }

    private NativeMethods.NOTIFYICONDATAW CreateData(uint flags)
    {
        var data = new NativeMethods.NOTIFYICONDATAW();
        data.cbSize = (uint)sizeof(NativeMethods.NOTIFYICONDATAW);
        data.hWnd = _hwnd;
        data.uID = TrayId;
        data.uFlags = flags;
        return data;
    }

    private bool AddIcon()
    {
        var data = CreateData(NIF_MESSAGE | NIF_ICON | NIF_TIP);
        data.uCallbackMessage = NativeMethods.WM_APP_TRAYICON;
        data.hIcon = _hIcon;
        SetFixed(data.szTip, 128, _lastTip.Length > 0 ? _lastTip : "KeyTime");
        _added = NativeMethods.Shell_NotifyIconW(NIM_ADD, ref data);
        return _added;
    }

    /// <summary>Called from the daemon timer; throttles shell updates to about once per second.</summary>
    public void Update(string tip)
    {
        if (tip.Length > 127) tip = tip[..127];
        if (_added && tip == _lastTip) return;

        long now = Environment.TickCount64;
        if (!_added)
        {
            _lastTip = tip;
            AddIcon();
            return;
        }
        if (now - _lastTipTick < 900) return;

        _lastTip = tip;
        _lastTipTick = now;
        var data = CreateData(NIF_TIP);
        SetFixed(data.szTip, 128, tip);
        if (!NativeMethods.Shell_NotifyIconW(NIM_MODIFY, ref data))
        {
            _added = false; // Explorer may have restarted; TaskbarCreated or next tick re-adds it.
        }
    }

    public void ShowBalloon(string title, string message)
    {
        if (!_added) return;
        var data = CreateData(NIF_INFO);
        SetFixed(data.szInfoTitle, 64, title);
        SetFixed(data.szInfo, 256, message);
        data.dwInfoFlags = NIIF_INFO;
        NativeMethods.Shell_NotifyIconW(NIM_MODIFY, ref data);
    }

    /// <summary>Returns true when the message was consumed by the tray icon.</summary>
    public bool HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (_taskbarCreated != 0 && msg == _taskbarCreated)
        {
            _added = false;
            AddIcon();
            return true;
        }

        if (msg == NativeMethods.WM_APP_TRAYICON)
        {
            int ev = (int)((long)lParam & 0xFFFF);
            if (ev == (int)NativeMethods.WM_LBUTTONUP)
            {
                long now = Environment.TickCount64;
                if (now - _lastOpenTick >= 600)
                {
                    _lastOpenTick = now;
                    _onOpen();
                }
                return true;
            }
            if (ev == (int)NativeMethods.WM_RBUTTONUP || ev == (int)NativeMethods.WM_CONTEXTMENU)
            {
                ShowMenu();
                return true;
            }
            return true;
        }

        if (msg == NativeMethods.WM_COMMAND)
        {
            int id = (int)((long)wParam & 0xFFFF);
            switch (id)
            {
                case (int)MenuOpen:
                    _onOpen();
                    return true;
                case (int)MenuExport:
                    _onExport();
                    return true;
                case (int)MenuAutoStart:
                    _onToggleAutoStart();
                    return true;
                case (int)MenuExit:
                    _onExit();
                    return true;
            }
        }

        return false;
    }

    private void ShowMenu()
    {
        IntPtr menu = NativeMethods.CreatePopupMenu();
        if (menu == IntPtr.Zero) return;
        try
        {
            NativeMethods.AppendMenuW(menu, MF_STRING, (UIntPtr)MenuOpen, "打开统计界面");
            NativeMethods.AppendMenuW(menu, MF_STRING, (UIntPtr)MenuExport, "导出今日 CSV");
            uint autoFlags = MF_STRING | (AutoStart.IsEnabled() ? MF_CHECKED : 0);
            NativeMethods.AppendMenuW(menu, autoFlags, (UIntPtr)MenuAutoStart, "开机自启");
            NativeMethods.AppendMenuW(menu, MF_SEPARATOR, UIntPtr.Zero, null);

            string summary = _getSummary();
            if (summary.Length > 0)
            {
                NativeMethods.AppendMenuW(menu, MF_STRING | MF_DISABLED | MF_GRAYED, UIntPtr.Zero, summary);
            }

            NativeMethods.AppendMenuW(menu, MF_SEPARATOR, UIntPtr.Zero, null);
            NativeMethods.AppendMenuW(menu, MF_STRING, (UIntPtr)MenuExit, "退出后台采集");
            NativeMethods.SetMenuDefaultItem(menu, MenuOpen, 0);

            NativeMethods.GetCursorPos(out var pt);
            NativeMethods.SetForegroundWindow(_hwnd);
            NativeMethods.TrackPopupMenu(
                menu,
                TPM_LEFTALIGN | TPM_BOTTOMALIGN | TPM_RIGHTBUTTON,
                pt.x, pt.y, 0, _hwnd, IntPtr.Zero);
            NativeMethods.PostMessageW(_hwnd, NativeMethods.WM_NULL, IntPtr.Zero, IntPtr.Zero);
        }
        finally
        {
            NativeMethods.DestroyMenu(menu);
        }
    }

    public void Dispose()
    {
        if (_added)
        {
            var data = CreateData(0);
            NativeMethods.Shell_NotifyIconW(NIM_DELETE, ref data);
            _added = false;
        }
        if (_hIcon != IntPtr.Zero)
        {
            if (_ownsIcon) NativeMethods.DestroyIcon(_hIcon);
            _hIcon = IntPtr.Zero;
        }
    }

    private static void SetFixed(char* dest, int capacity, string text)
    {
        int n = Math.Min(text.Length, capacity - 1);
        for (int i = 0; i < n; i++) dest[i] = text[i];
        dest[n] = '\0';
    }
}
#endif