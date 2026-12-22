using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using KeyMouseStats.Interop;

namespace KeyMouseStats.Core;

/// <summary>
/// Background collector. Everything except the named-pipe command handler runs on the
/// message-loop thread, so input counters and daily stats need no locking.
/// </summary>
public sealed class DaemonHost
{
    private const double IdleThresholdSeconds = 60.0;
    private const double FlushIntervalSeconds = 2.0;
    private const double KeepAwakeRefreshSeconds = 15.0;
    private const uint TimerId = 1;
    private const uint TimerIntervalMs = 400;

    private static DaemonHost? s_current;

    private readonly AppPaths _paths;
    private readonly bool _countInjected;
    private readonly bool _testApi;
    private readonly bool _testForceUnlocked;
    private readonly bool _testIsolateInput;
    private bool _simulatingInput;
    private readonly object _keepLock = new();

    private Mutex? _mutex;
    private DailyStats _stats = new();
    private IntPtr _hwnd;
    private IntPtr _kbdHook;
    private IntPtr _mouseHook;
    private IntPtr _powerNotify;
    private bool _wtsRegistered;
    private bool _disconnected;
    private bool _desktopLocked;
    private bool _displayOn = true;

    private DateTime _lastTick;
    private DateTime _lastFlush;
    private DateTime _lastInput = DateTime.MinValue;
    private DateTime _lastHookAttempt = DateTime.MinValue;
    private double _secondAccumulator;
    private bool _dirty;
    private bool _timerActive;

    private int _wheelVerticalRemainder;
    private int _wheelHorizontalRemainder;

    // Keep-awake state shared with the IPC thread.
    private int _keepStep;
    private int _keepMode = KeepAwakeMode.Off;
    private DateTime _keepUntilUtc;
    private bool _keepAwakeApplied;
    private DateTime _lastKeepAwakeApplyUtc = DateTime.MinValue;
    private bool _keepAwakeCallFailedLogged;

    private int _flushRequested;
    private int _shutdownRequested;
    private volatile bool _shuttingDown;
    private IpcServer? _ipcServer;
    private bool _cleanedUp;

    public DaemonHost(AppPaths paths)
    {
        _paths = paths;
        _countInjected = Environment.GetEnvironmentVariable("KEYMOUSE_STATS_COUNT_INJECTED") == "1";
        _testApi = Environment.GetEnvironmentVariable("KEYMOUSE_STATS_TEST_API") == "1";
        _testForceUnlocked = _testApi && Environment.GetEnvironmentVariable("KEYMOUSE_STATS_TEST_UNLOCKED") == "1";
        _testIsolateInput = _testApi && Environment.GetEnvironmentVariable("KEYMOUSE_STATS_TEST_ISOLATE") == "1";
    }

    public int Run()
    {
        _paths.EnsureDirectories();

        _mutex = new Mutex(initiallyOwned: true, name: Ipc.MutexNameFor(_paths), out bool createdNew);
        if (!createdNew)
        {
            _mutex.Dispose();
            _mutex = null;
            return 0; // A collector is already running for this user session.
        }

        DaemonLog.Write(_paths, $"daemon starting pid={Environment.ProcessId} home={_paths.Home} countInjected={_countInjected}");
        s_current = this;

        try
        {
            string today = AppPaths.TodayString();
            var load = StatsStore.Load(_paths, today);
            _stats = load.Stats;
            _dirty = false;

            if (!InitializeWindow() || !InstallHooks(force: true))
            {
                // Hook installation is retried by the timer; window failure is fatal.
                if (_hwnd == IntPtr.Zero)
                {
                    DaemonLog.Write(_paths, "fatal: failed to create hidden message window");
                    return 3;
                }
            }

            _desktopLocked = !_testForceUnlocked && IsDesktopLocked();
            _lastTick = DateTime.Now;
            _lastFlush = _lastTick;
            if (load.Error != null)
            {
                DaemonLog.Write(_paths, "warning: existing stats file could not be parsed, starting fresh: " + load.Error);
            }

            RegisterSessionNotifications();
            NativeMethods.SetTimer(_hwnd, (UIntPtr)TimerId, TimerIntervalMs, IntPtr.Zero);
            _timerActive = true;

            _ipcServer = new IpcServer(Ipc.PipeNameFor(_paths), HandleIpcCommand, RequestShutdown);
            _ipcServer.Start();

            RunMessageLoop();
        }
        catch (Exception ex)
        {
            DaemonLog.Write(_paths, "fatal: " + ex);
            return 4;
        }
        finally
        {
            Cleanup();
        }

        return 0;
    }

    // ------------------------------------------------------------------ setup / teardown

    private unsafe bool InitializeWindow()
    {
        IntPtr hInstance = NativeMethods.GetModuleHandleW(null);
        const string className = "KeyMouseStatsDaemonWindow";
        IntPtr classNamePtr = Marshal.StringToHGlobalUni(className);
        try
        {
            var wc = new NativeMethods.WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<NativeMethods.WNDCLASSEXW>(),
                style = 0,
                lpfnWndProc = (IntPtr)(delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr, IntPtr>)&StaticWndProc,
                hInstance = hInstance,
                lpszClassName = classNamePtr,
            };

            NativeMethods.RegisterClassExW(ref wc);
            _hwnd = NativeMethods.CreateWindowExW(
                0, className, "KeyMouseStats", 0,
                0, 0, 0, 0,
                IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);

            if (_hwnd == IntPtr.Zero)
            {
                DaemonLog.Write(_paths, "CreateWindowExW failed: " + Marshal.GetLastWin32Error());
                return false;
            }
            return true;
        }
        finally
        {
            Marshal.FreeHGlobal(classNamePtr);
        }
    }

    private unsafe bool InstallHooks(bool force)
    {
        if (_hwnd == IntPtr.Zero) return false;
        var now = DateTime.Now;
        if (!force && (now - _lastHookAttempt).TotalSeconds < 3.0) return _kbdHook != IntPtr.Zero || _mouseHook != IntPtr.Zero;
        _lastHookAttempt = now;

        IntPtr hModule = NativeMethods.GetModuleHandleW(null);

        if (_kbdHook == IntPtr.Zero)
        {
            _kbdHook = NativeMethods.SetWindowsHookExW(
                NativeMethods.WH_KEYBOARD_LL,
                (IntPtr)(delegate* unmanaged[Stdcall]<int, IntPtr, IntPtr, IntPtr>)&StaticKeyboardHook,
                hModule, 0);
            if (_kbdHook == IntPtr.Zero)
                DaemonLog.Write(_paths, "SetWindowsHookExW(KEYBOARD_LL) failed: " + Marshal.GetLastWin32Error());
            else
                DaemonLog.Write(_paths, "keyboard hook installed");
        }

        if (_mouseHook == IntPtr.Zero)
        {
            _mouseHook = NativeMethods.SetWindowsHookExW(
                NativeMethods.WH_MOUSE_LL,
                (IntPtr)(delegate* unmanaged[Stdcall]<int, IntPtr, IntPtr, IntPtr>)&StaticMouseHook,
                hModule, 0);
            if (_mouseHook == IntPtr.Zero)
                DaemonLog.Write(_paths, "SetWindowsHookExW(MOUSE_LL) failed: " + Marshal.GetLastWin32Error());
            else
                DaemonLog.Write(_paths, "mouse hook installed");
        }

        return _kbdHook != IntPtr.Zero && _mouseHook != IntPtr.Zero;
    }

    private void RegisterSessionNotifications()
    {
        if (_hwnd == IntPtr.Zero) return;

        _wtsRegistered = NativeMethods.WTSRegisterSessionNotification(_hwnd, 0);
        if (!_wtsRegistered)
        {
            DaemonLog.Write(_paths, "WTSRegisterSessionNotification failed; lock state will be polled. error=" + Marshal.GetLastWin32Error());
        }

        Guid guid = NativeMethods.GuidConsoleDisplayState;
        _powerNotify = NativeMethods.RegisterPowerSettingNotification(_hwnd, ref guid, 0);
        if (_powerNotify == IntPtr.Zero)
        {
            DaemonLog.Write(_paths, "RegisterPowerSettingNotification failed; display state assumed on. error=" + Marshal.GetLastWin32Error());
        }
    }

    private void RunMessageLoop()
    {
        while (NativeMethods.GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
        {
            NativeMethods.TranslateMessage(ref msg);
            NativeMethods.DispatchMessageW(ref msg);
        }
    }

    private void Cleanup()
    {
        if (_cleanedUp) return;
        _cleanedUp = true;
        _shuttingDown = true;

        if (_timerActive && _hwnd != IntPtr.Zero)
        {
            NativeMethods.KillTimer(_hwnd, (UIntPtr)TimerId);
            _timerActive = false;
        }

        if (_kbdHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_kbdHook);
            _kbdHook = IntPtr.Zero;
        }
        if (_mouseHook != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }
        if (_wtsRegistered && _hwnd != IntPtr.Zero)
        {
            NativeMethods.WTSUnRegisterSessionNotification(_hwnd);
            _wtsRegistered = false;
        }
        if (_powerNotify != IntPtr.Zero)
        {
            NativeMethods.UnregisterPowerSettingNotification(_powerNotify);
            _powerNotify = IntPtr.Zero;
        }

        // Release any display/sleep request held by this thread.
        NativeMethods.SetThreadExecutionState(NativeMethods.ES_CONTINUOUS);
        _keepAwakeApplied = false;

        if (_dirty || !File.Exists(_paths.FileForDate(_stats.Date)))
        {
            try
            {
                Flush(DateTime.Now);
            }
            catch (Exception ex)
            {
                DaemonLog.Write(_paths, "final flush failed: " + ex.Message);
            }
        }

        _ipcServer?.Stop();
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.DestroyWindow(_hwnd);
            _hwnd = IntPtr.Zero;
        }

        DaemonLog.Write(_paths, "daemon stopped");
        s_current = null;
        if (_mutex != null)
        {
            try { _mutex.ReleaseMutex(); } catch { }
            _mutex.Dispose();
            _mutex = null;
        }
    }

    // ------------------------------------------------------------------ window / hooks callbacks

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static IntPtr StaticWndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        var host = s_current;
        if (host != null)
        {
            try
            {
                switch (msg)
                {
                    case NativeMethods.WM_TIMER:
                        host.OnTimer();
                        return IntPtr.Zero;
                    case NativeMethods.WM_WTSSESSION_CHANGE:
                        host.OnSessionChange((int)wParam.ToInt64());
                        return IntPtr.Zero;
                    case NativeMethods.WM_POWERBROADCAST:
                        host.OnPowerBroadcast(wParam, lParam);
                        return IntPtr.Zero;
                    case NativeMethods.WM_CLOSE:
                        NativeMethods.DestroyWindow(hwnd);
                        return IntPtr.Zero;
                    case NativeMethods.WM_DESTROY:
                        NativeMethods.PostQuitMessage(0);
                        return IntPtr.Zero;
                    case NativeMethods.WM_APP_SIMULATE_INPUT:
                    {
                        // Test-only path: invokes the same input handlers on the UI thread.
                        int packed = (int)wParam.ToInt64();
                        int message = packed - 1_000_000;
                        host._simulatingInput = true;
                        try
                        {
                            if (message == NativeMethods.WM_KEYDOWN || message == NativeMethods.WM_SYSKEYDOWN)
                                host.OnKeyboardHook(message, lParam);
                            else
                                host.OnMouseHook(message, lParam);
                        }
                        finally
                        {
                            host._simulatingInput = false;
                        }
                        return IntPtr.Zero;
                    }
                }
            }
            catch (Exception ex)
            {
                try { DaemonLog.Write(host._paths, "wndproc error: " + ex.Message); } catch { }
            }
        }
        return NativeMethods.DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static IntPtr StaticKeyboardHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        var host = s_current;
        if (nCode >= 0 && host != null)
        {
            try { host.OnKeyboardHook((int)wParam.ToInt64(), lParam); }
            catch { /* Never let an exception cross a native callback. */ }
        }
        return NativeMethods.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static IntPtr StaticMouseHook(int nCode, IntPtr wParam, IntPtr lParam)
    {
        var host = s_current;
        if (nCode >= 0 && host != null)
        {
            try { host.OnMouseHook((int)wParam.ToInt64(), lParam); }
            catch { /* Never let an exception cross a native callback. */ }
        }
        return NativeMethods.CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    private void OnKeyboardHook(int message, IntPtr lParam)
    {
        if (_testIsolateInput && !_simulatingInput) return;
        if (message != NativeMethods.WM_KEYDOWN && message != NativeMethods.WM_SYSKEYDOWN) return;

        var kb = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
        if (!_countInjected && (kb.flags & NativeMethods.LLKHF_INJECTED) != 0) return;

        string key = KeyNames.FromVirtualKey(kb.vkCode, kb.scanCode, kb.flags);
        var now = DateTime.Now;
        EnsureCurrentDay(now);

        _stats.Keyboard.TryGetValue(key, out int current);
        _stats.Keyboard[key] = current + 1;
        RegisterInput(now);
    }

    private void OnMouseHook(int message, IntPtr lParam)
    {
        if (_testIsolateInput && !_simulatingInput) return;
        var mouse = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
        if (!_countInjected && (mouse.flags & NativeMethods.LLMHF_INJECTED) != 0) return;

        var now = DateTime.Now;
        EnsureCurrentDay(now);

        switch (message)
        {
            case NativeMethods.WM_LBUTTONDOWN:
                IncrementMouse("Left");
                RegisterInput(now);
                break;
            case NativeMethods.WM_RBUTTONDOWN:
                IncrementMouse("Right");
                RegisterInput(now);
                break;
            case NativeMethods.WM_MBUTTONDOWN:
                IncrementMouse("Middle");
                RegisterInput(now);
                break;
            case NativeMethods.WM_XBUTTONDOWN:
                int xButton = (int)((mouse.mouseData >> 16) & 0xFFFF);
                IncrementMouse(xButton == 2 ? "X2" : "X1");
                RegisterInput(now);
                break;
            case NativeMethods.WM_MOUSEWHEEL:
            {
                int delta = (short)((mouse.mouseData >> 16) & 0xFFFF);
                if (ApplyWheel(ref _wheelVerticalRemainder, delta, "Up", "Down")) RegisterInput(now);
                break;
            }
            case NativeMethods.WM_MOUSEHWHEEL:
            {
                int delta = (short)((mouse.mouseData >> 16) & 0xFFFF);
                if (ApplyWheel(ref _wheelHorizontalRemainder, delta, "Right", "Left")) RegisterInput(now);
                break;
            }
        }
    }

    private void IncrementMouse(string button)
    {
        _stats.MouseButtons.TryGetValue(button, out int current);
        _stats.MouseButtons[button] = current + 1;
    }

    /// <summary>Accumulates raw wheel deltas so high-resolution wheels count one notch per 120 units.</summary>
    private bool ApplyWheel(ref int remainder, int delta, string positiveName, string negativeName)
    {
        if (delta == 0) return false;
        if ((remainder > 0 && delta < 0) || (remainder < 0 && delta > 0)) remainder = 0;
        remainder += delta;

        bool counted = false;
        while (Math.Abs(remainder) >= 120)
        {
            if (remainder > 0)
            {
                remainder -= 120;
                _stats.Wheel.TryGetValue(positiveName, out int v);
                _stats.Wheel[positiveName] = v + 1;
            }
            else
            {
                remainder += 120;
                _stats.Wheel.TryGetValue(negativeName, out int v);
                _stats.Wheel[negativeName] = v + 1;
            }
            counted = true;
        }
        return counted;
    }

    private void RegisterInput(DateTime now)
    {
        if (_stats.FirstInputAt == null)
        {
            _stats.FirstInputAt = StatsText.Timestamp(now);
        }
        _stats.LastInputAt = StatsText.Timestamp(now);
        _lastInput = now;
        _dirty = true;
    }

    // ------------------------------------------------------------------ timer / statistics

    private void OnTimer()
    {
        if (_shuttingDown) return;

        var now = DateTime.Now;
        EnsureCurrentDay(now);

        double dt = (now - _lastTick).TotalSeconds;
        _lastTick = now;
        if (dt > 0 && dt < 5.0)
        {
            _secondAccumulator += dt;
        }

        while (_secondAccumulator >= 1.0 && !_shuttingDown)
        {
            _secondAccumulator -= 1.0;
            OnSecond(now);
        }

        UpdateKeepAwake(now);

        if (Interlocked.Exchange(ref _flushRequested, 0) != 0)
        {
            TryFlush(now);
        }
        else if (_dirty && (now - _lastFlush).TotalSeconds >= FlushIntervalSeconds)
        {
            TryFlush(now);
        }

        if ((_kbdHook == IntPtr.Zero || _mouseHook == IntPtr.Zero) &&
            (now - _lastHookAttempt).TotalSeconds >= 3.0)
        {
            InstallHooks(force: false);
        }
    }

    private void OnSecond(DateTime now)
    {
        _stats.RuntimeSeconds++;

        if (!_wtsRegistered)
        {
            _desktopLocked = IsDesktopLocked();
        }

        bool paused = !_testForceUnlocked && (_desktopLocked || _disconnected);
        if (paused)
        {
            _stats.LockedSeconds++;
        }
        else if (_displayOn)
        {
            _stats.ScreenOnSeconds++;
            if (_lastInput != DateTime.MinValue && (now - _lastInput).TotalSeconds <= IdleThresholdSeconds)
                _stats.ActiveSeconds++;
            else
                _stats.IdleSeconds++;
        }
        else
        {
            _stats.ScreenOffSeconds++;
        }

        if (_keepAwakeApplied)
        {
            _stats.KeepAwakeSeconds++;
        }

        _dirty = true;
    }

    private void EnsureCurrentDay(DateTime now)
    {
        string today = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (string.Equals(today, _stats.Date, StringComparison.Ordinal)) return;

        if (_dirty)
        {
            // This only happens at midnight; the one-off atomic write is quick enough for a hook callback.
            try { Flush(now); }
            catch (Exception ex) { DaemonLog.Write(_paths, "rollover flush failed: " + ex.Message); }
        }

        _stats = new DailyStats { Date = today };
        _wheelVerticalRemainder = 0;
        _wheelHorizontalRemainder = 0;
        _dirty = true;
        _lastFlush = DateTime.MinValue;
        DaemonLog.Write(_paths, "new day: " + today);
    }

    private void TryFlush(DateTime now)
    {
        try
        {
            Flush(now);
        }
        catch (Exception ex)
        {
            // Keep dirty=true and retry on the next tick; avoid spamming the log.
            if ((now - _lastFlush).TotalSeconds >= 30.0)
            {
                DaemonLog.Write(_paths, "flush failed: " + ex.Message);
                _lastFlush = now;
            }
        }
    }

    private void Flush(DateTime now)
    {
        _stats.UpdatedAt = StatsText.Timestamp(now);
        StatsStore.SaveAtomic(_paths, _stats);
        _dirty = false;
        _lastFlush = now;
    }

    private void UpdateKeepAwake(DateTime now)
    {
        bool requested;
        lock (_keepLock)
        {
            if (_keepMode == KeepAwakeMode.Timed && DateTime.UtcNow >= _keepUntilUtc)
            {
                _keepMode = KeepAwakeMode.Off;
                _keepStep = 0;
            }
            requested = _keepMode != KeepAwakeMode.Off;
        }

        bool paused = !_testForceUnlocked && (_desktopLocked || _disconnected);
        bool desired = requested && !paused;
        double sinceApply = (now - _lastKeepAwakeApplyUtc).TotalSeconds;

        if (desired != _keepAwakeApplied || (desired && sinceApply >= KeepAwakeRefreshSeconds))
        {
            uint flags = NativeMethods.ES_CONTINUOUS;
            if (desired) flags |= NativeMethods.ES_SYSTEM_REQUIRED | NativeMethods.ES_DISPLAY_REQUIRED;

            uint result = NativeMethods.SetThreadExecutionState(flags);
            _lastKeepAwakeApplyUtc = now;
            if (desired && result == 0)
            {
                if (!_keepAwakeCallFailedLogged)
                {
                    DaemonLog.Write(_paths, "SetThreadExecutionState failed: " + Marshal.GetLastWin32Error());
                    _keepAwakeCallFailedLogged = true;
                }
            }
            else
            {
                if (result != 0) _keepAwakeCallFailedLogged = false;
                _keepAwakeApplied = desired;
            }
        }
    }

    // ------------------------------------------------------------------ session / power events

    private void OnSessionChange(int code)
    {
        switch (code)
        {
            case NativeMethods.WTS_SESSION_LOCK:
            case NativeMethods.WTS_SESSION_LOGOFF:
                _desktopLocked = true;
                break;
            case NativeMethods.WTS_SESSION_UNLOCK:
            case NativeMethods.WTS_SESSION_LOGON:
                _desktopLocked = false;
                break;
            case NativeMethods.WTS_CONSOLE_DISCONNECT:
            case NativeMethods.WTS_REMOTE_DISCONNECT:
                _disconnected = true;
                break;
            case NativeMethods.WTS_CONSOLE_CONNECT:
            case NativeMethods.WTS_REMOTE_CONNECT:
                _disconnected = false;
                _desktopLocked = IsDesktopLocked();
                break;
        }
    }

    private void OnPowerBroadcast(IntPtr wParam, IntPtr lParam)
    {
        if ((uint)wParam.ToInt64() != NativeMethods.PBT_POWERSETTINGCHANGE || lParam == IntPtr.Zero) return;
        Guid setting = Marshal.PtrToStructure<Guid>(lParam);
        if (setting != NativeMethods.GuidConsoleDisplayState) return;

        // POWERBROADCAST_SETTING: GUID (16 bytes), DataLength (4 bytes), Data (4 bytes).
        int state = Marshal.ReadInt32(lParam, 20);
        if (_testForceUnlocked)
        {
            _displayOn = true;
            return;
        }
        _displayOn = state != 0; // 0 = off, 1 = on, 2 = dimmed
    }

    private static bool IsDesktopLocked()
    {
        IntPtr hDesk = NativeMethods.OpenInputDesktop(0, false, 0x0001 /* DESKTOP_READOBJECTS */);
        if (hDesk == IntPtr.Zero) return true;

        IntPtr buffer = IntPtr.Zero;
        try
        {
            buffer = Marshal.AllocHGlobal(512);
            if (NativeMethods.GetUserObjectInformationW(hDesk, 2 /* UOI_NAME */, buffer, 512, out _))
            {
                string? name = Marshal.PtrToStringUni(buffer);
                return name != null && name.StartsWith("Winlogon", StringComparison.OrdinalIgnoreCase);
            }
            return false;
        }
        finally
        {
            if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer);
            NativeMethods.CloseDesktop(hDesk);
        }
    }

    // ------------------------------------------------------------------ IPC

    private void RequestShutdown()
    {
        if (Interlocked.Exchange(ref _shutdownRequested, 1) != 0) return;
        _shuttingDown = true;
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.PostMessageW(_hwnd, NativeMethods.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        }
    }

    private string HandleIpcCommand(string raw)
    {
        string command = raw.Trim().ToUpperInvariant();
        if (command.Length == 0) return "ERR=empty";

        if (command == "PING") return "PONG";
        if (command == "STATUS") return BuildStatus();

        if (command == "FLUSH")
        {
            Interlocked.Exchange(ref _flushRequested, 1);
            return "OK";
        }

        if (command == "SHUTDOWN")
        {
            // The server invokes RequestShutdown only after the OK response has been flushed.
            return "OK";
        }

        if (command.StartsWith("SIMULATE", StringComparison.Ordinal))
        {
            if (!_testApi) return "ERR=unknown command";
            return HandleSimulate(raw);
        }

        if (command == "KEEP_AWAKE_CYCLE")
        {
            lock (_keepLock)
            {
                _keepStep = (_keepStep + 1) % KeepAwakePolicy.StepCount;
                ApplyStepLocked(_keepStep);
            }
            return "OK\n" + BuildStatus();
        }

        if (command.StartsWith("KEEP_AWAKE ", StringComparison.Ordinal))
        {
            string spec = raw.Trim()[(raw.Trim().IndexOf(' ') + 1)..].Trim().ToLowerInvariant();
            if (SetKeepAwakeSpec(spec))
                return "OK\n" + BuildStatus();
            return "ERR=invalid keep-awake value (use off, on, cycle, 30m, 1h, 45s ...)";
        }

        return "ERR=unknown command";
    }

    /// <summary>Test-only backdoor enabled by KEYMOUSE_STATS_TEST_API=1; drives the real input handlers via window messages.</summary>
    private string HandleSimulate(string raw)
    {
        string[] parts = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3) return "ERR=usage: SIMULATE KEY|MOUSE|WHEEL ...";

        string kind = parts[1].ToUpperInvariant();
        int count = 1;
        if (parts.Length >= 4 && kind != "WHEEL")
        {
            if (!int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out count) || count < 1 || count > 10000)
                return "ERR=invalid count";
        }

        if (kind == "KEY")
        {
            if (!uint.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out uint vk) || vk > 0xFF)
                return "ERR=invalid vk";
            var kb = new NativeMethods.KBDLLHOOKSTRUCT { vkCode = vk, scanCode = 0, flags = 0 };
            IntPtr ptr = Marshal.AllocHGlobal(Marshal.SizeOf<NativeMethods.KBDLLHOOKSTRUCT>());
            try
            {
                Marshal.StructureToPtr(kb, ptr, false);
                for (int i = 0; i < count; i++)
                {
                    NativeMethods.SendMessageW(_hwnd, NativeMethods.WM_APP_SIMULATE_INPUT,
                        new IntPtr(1_000_000 + NativeMethods.WM_KEYDOWN), ptr);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(ptr);
            }
            return "OK";
        }

        if (kind == "MOUSE")
        {
            int message;
            uint data = 0;
            switch (parts[2].ToLowerInvariant())
            {
                case "left": message = NativeMethods.WM_LBUTTONDOWN; break;
                case "right": message = NativeMethods.WM_RBUTTONDOWN; break;
                case "middle": message = NativeMethods.WM_MBUTTONDOWN; break;
                case "x1": message = NativeMethods.WM_XBUTTONDOWN; data = 1u << 16; break;
                case "x2": message = NativeMethods.WM_XBUTTONDOWN; data = 2u << 16; break;
                default: return "ERR=invalid mouse button";
            }
            return SendSimulatedMouse(message, data, count);
        }

        if (kind == "WHEEL")
        {
            if (parts.Length < 4) return "ERR=usage: SIMULATE WHEEL v|h <delta> [count]";
            string axis = parts[2].ToLowerInvariant();
            if (axis != "v" && axis != "h") return "ERR=axis must be v or h";
            if (!int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int delta) || delta == 0 || Math.Abs(delta) > 12000)
                return "ERR=invalid delta";
            if (parts.Length >= 5 && (!int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out count) || count < 1 || count > 10000))
                return "ERR=invalid count";
            int message = axis == "v" ? NativeMethods.WM_MOUSEWHEEL : NativeMethods.WM_MOUSEHWHEEL;
            uint data = (uint)(ushort)(short)delta << 16;
            return SendSimulatedMouse(message, data, count);
        }

        return "ERR=unknown simulate kind";
    }

    private string SendSimulatedMouse(int message, uint mouseData, int count)
    {
        var ms = new NativeMethods.MSLLHOOKSTRUCT { mouseData = mouseData, flags = 0 };
        IntPtr ptr = Marshal.AllocHGlobal(Marshal.SizeOf<NativeMethods.MSLLHOOKSTRUCT>());
        try
        {
            Marshal.StructureToPtr(ms, ptr, false);
            for (int i = 0; i < count; i++)
            {
                NativeMethods.SendMessageW(_hwnd, NativeMethods.WM_APP_SIMULATE_INPUT,
                    new IntPtr(1_000_000 + message), ptr);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
        return "OK";
    }

    private bool SetKeepAwakeSpec(string spec)
    {
        lock (_keepLock)
        {
            switch (spec)
            {
                case "off":
                case "0":
                    _keepStep = 0;
                    ApplyStepLocked(0);
                    return true;
                case "on":
                case "forever":
                    _keepStep = 4;
                    ApplyStepLocked(4);
                    return true;
                case "cycle":
                    _keepStep = (_keepStep + 1) % KeepAwakePolicy.StepCount;
                    ApplyStepLocked(_keepStep);
                    return true;
            }

            if (!KeepAwakePolicy.TryParseDuration(spec, out int seconds)) return false;

            _keepStep = seconds == 1800 ? 1 : seconds == 3600 ? 2 : seconds == 7200 ? 3 : 1;
            _keepMode = KeepAwakeMode.Timed;
            _keepUntilUtc = DateTime.UtcNow.AddSeconds(seconds);
            return true;
        }
    }

    private void ApplyStepLocked(int step)
    {
        var (mode, seconds) = KeepAwakePolicy.ForStep(step);
        _keepMode = mode;
        _keepUntilUtc = mode == KeepAwakeMode.Timed ? DateTime.UtcNow.AddSeconds(seconds) : default;
    }

    private string BuildStatus()
    {
        int mode;
        int remaining = 0;
        int step;
        lock (_keepLock)
        {
            if (_keepMode == KeepAwakeMode.Timed)
            {
                double left = (_keepUntilUtc - DateTime.UtcNow).TotalSeconds;
                if (left <= 0)
                {
                    _keepMode = KeepAwakeMode.Off;
                    _keepStep = 0;
                }
                else
                {
                    remaining = (int)Math.Ceiling(left);
                }
            }
            mode = _keepMode;
            step = _keepStep;
        }

        var (nextMode, nextSeconds) = KeepAwakePolicy.ForStep(step + 1);

        var sb = new StringBuilder(160);
        sb.Append("RUNNING=1\n");
        sb.Append("PID=").Append(Environment.ProcessId).Append('\n');
        sb.Append("TODAY=").Append(_stats.Date).Append('\n');
        sb.Append("KEEP_AWAKE_MODE=").Append(mode).Append('\n');
        sb.Append("KEEP_AWAKE_REMAINING=").Append(remaining).Append('\n');
        sb.Append("KEEP_AWAKE_NEXT_MODE=").Append(nextMode).Append('\n');
        sb.Append("KEEP_AWAKE_NEXT_SECONDS=").Append(nextSeconds);
        return sb.ToString();
    }
}

/// <summary>Single-threaded named-pipe server for control commands from the TUI / CLI.</summary>
internal sealed class IpcServer
{
    private readonly string _pipeName;
    private readonly Func<string, string> _handler;
    private readonly Action _onShutdown;
    private readonly Thread _thread;
    private volatile bool _stopping;

    public IpcServer(string pipeName, Func<string, string> handler, Action onShutdown)
    {
        _pipeName = pipeName;
        _handler = handler;
        _onShutdown = onShutdown;
        _thread = new Thread(Run) { IsBackground = true, Name = "KeyMouseStats IPC" };
    }

    public void Start() => _thread.Start();

    public void Stop()
    {
        _stopping = true;
        try
        {
            using var client = new System.IO.Pipes.NamedPipeClientStream(".", _pipeName, System.IO.Pipes.PipeDirection.InOut);
            client.Connect(80);
        }
        catch
        {
            // Wakes WaitForConnection if it happened to be listening.
        }
    }

    private void Run()
    {
        while (!_stopping)
        {
            System.IO.Pipes.NamedPipeServerStream? server = null;
            try
            {
                server = new System.IO.Pipes.NamedPipeServerStream(
                    _pipeName,
                    System.IO.Pipes.PipeDirection.InOut,
                    1,
                    System.IO.Pipes.PipeTransmissionMode.Byte,
                    System.IO.Pipes.PipeOptions.CurrentUserOnly);

                server.WaitForConnection();
                if (_stopping) break;

                using var reader = new StreamReader(server, Encoding.UTF8, false, 1024, leaveOpen: true);
                using var writer = new StreamWriter(server, new UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true };

                while (server.IsConnected && !_stopping)
                {
                    string? line = reader.ReadLine();
                    if (line == null) break;

                    string response;
                    try
                    {
                        response = _handler(line);
                    }
                    catch (Exception ex)
                    {
                        response = "ERR=" + ex.Message.Replace('\n', ' ').Replace('\r', ' ');
                    }

                    foreach (string part in response.Split('\n'))
                    {
                        writer.WriteLine(part.TrimEnd('\r'));
                    }
                    writer.WriteLine("END");
                    writer.Flush();

                    if (line.Trim().Equals("SHUTDOWN", StringComparison.OrdinalIgnoreCase))
                    {
                        _onShutdown();
                        break;
                    }
                }
            }
            catch
            {
                if (!_stopping) Thread.Sleep(100);
            }
            finally
            {
                try { server?.Dispose(); } catch { }
            }
        }
    }
}