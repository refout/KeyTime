using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using KeyTime.Core;

namespace KeyTime.Platform;

/// <summary>
/// macOS global input capture via CGEventTap (CoreGraphics). Requires Accessibility permission
/// for the KeyTime executable in System Settings → Privacy &amp; Security → Accessibility.
/// </summary>
internal sealed class MacInputSource : IInputSource
{
    private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string ApplicationServices = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";

    private const uint CGEventTapOptionListenOnly = 1;
    private const uint CGEventTypeLeftMouseDown = 1;
    private const uint CGEventTypeRightMouseDown = 3;
    private const uint CGEventTypeKeyDown = 10;
    private const uint CGEventTypeScrollWheel = 22;
    private const uint CGEventTypeOtherMouseDown = 25;
    private const uint CGKeyboardEventKeycode = 9;
    private const uint CGMouseEventButtonNumber = 3;
    private const uint CGScrollWheelEventDeltaAxis1 = 11;
    private const uint CGScrollWheelEventDeltaAxis2 = 12;
    private const uint CFStringEncodingUtf8 = 0x08000100;

    private static MacInputSource? s_current;

    [DllImport(ApplicationServices)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool AXIsProcessTrusted();

    [DllImport(CoreGraphics)]
    private static extern IntPtr CGEventTapCreate(uint tap, uint place, uint options, ulong eventsOfInterest, IntPtr callback, IntPtr userInfo);

    [DllImport(CoreGraphics)]
    private static extern void CGEventTapEnable(IntPtr tap, [MarshalAs(UnmanagedType.U1)] bool enable);

    [DllImport(CoreGraphics)]
    private static extern long CGEventGetIntegerValueField(IntPtr eventRef, uint field);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFMachPortCreateRunLoopSource(IntPtr allocator, IntPtr tap, nint order);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFRunLoopGetCurrent();

    [DllImport(CoreFoundation)]
    private static extern void CFRunLoopAddSource(IntPtr runLoop, IntPtr source, IntPtr mode);

    [DllImport(CoreFoundation)]
    private static extern void CFRunLoopStop(IntPtr runLoop);

    [DllImport(CoreFoundation)]
    private static extern int CFRunLoopRunInMode(IntPtr mode, double seconds, [MarshalAs(UnmanagedType.U1)] bool returnAfterSourceHandled);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFStringCreateWithCString(IntPtr allocator, string value, uint encoding);

    [DllImport(CoreFoundation)]
    private static extern void CFRelease(IntPtr cf);

    private Action<RawInputEvent>? _onInput;
    private Thread? _thread;
    private volatile bool _stopping;
    private IntPtr _tap;
    private IntPtr _runLoop;

    public string Status { get; private set; } = "not started";

    public unsafe bool Start(Action<RawInputEvent> onInput, Action<string> log)
    {
        _onInput = onInput;

        if (!OperatingSystem.IsMacOS())
        {
            Status = "unsupported";
            return false;
        }

        try
        {
            if (!AXIsProcessTrusted())
            {
                Status = "needs Accessibility permission";
                log("macOS: Accessibility permission not granted; grant it to KeyTime in System Settings > Privacy & Security > Accessibility, then restart the daemon");
                return false;
            }

            ulong mask = (1UL << (int)CGEventTypeKeyDown)
                       | (1UL << (int)CGEventTypeLeftMouseDown)
                       | (1UL << (int)CGEventTypeRightMouseDown)
                       | (1UL << (int)CGEventTypeOtherMouseDown)
                       | (1UL << (int)CGEventTypeScrollWheel);

            IntPtr callback = (IntPtr)(delegate* unmanaged[Cdecl]<IntPtr, uint, IntPtr, IntPtr, IntPtr>)&TapCallback;
            IntPtr tap = CGEventTapCreate(0 /* HID */, 1 /* Session */, CGEventTapOptionListenOnly, mask, callback, IntPtr.Zero);
            if (tap == IntPtr.Zero)
            {
                Status = "event tap failed";
                log("macOS: CGEventTapCreate failed (Accessibility permission missing or unsupported session); input capture disabled");
                return false;
            }

            _tap = tap;
            _stopping = false;
            s_current = this;
            _thread = new Thread(RunLoop) { IsBackground = true, Name = "KeyTime CGEventTap" };
            _thread.Start();
            Status = "CGEventTap";
            log("macOS: CGEventTap installed");
            return true;
        }
        catch (Exception ex)
        {
            Status = "error: " + ex.Message;
            log("macOS: input capture unavailable: " + ex.Message);
            return false;
        }
    }

    private void RunLoop()
    {
        IntPtr source = IntPtr.Zero;
        IntPtr mode = IntPtr.Zero;
        try
        {
            source = CFMachPortCreateRunLoopSource(IntPtr.Zero, _tap, 0);
            mode = CFStringCreateWithCString(IntPtr.Zero, "kCFRunLoopDefaultMode", CFStringEncodingUtf8);
            IntPtr runLoop = CFRunLoopGetCurrent();
            _runLoop = runLoop;
            CFRunLoopAddSource(runLoop, source, mode);
            CGEventTapEnable(_tap, true);

            while (!_stopping)
            {
                CFRunLoopRunInMode(mode, 0.2, false);
            }

            CGEventTapEnable(_tap, false);
        }
        catch
        {
            // Never crash the daemon from the input loop thread.
        }
        finally
        {
            if (mode != IntPtr.Zero) CFRelease(mode);
            if (source != IntPtr.Zero) CFRelease(source);
            if (_tap != IntPtr.Zero)
            {
                try { CFRelease(_tap); } catch { }
                _tap = IntPtr.Zero;
            }
            _runLoop = IntPtr.Zero;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static IntPtr TapCallback(IntPtr proxy, uint type, IntPtr eventRef, IntPtr refcon)
    {
        var source = s_current;
        if (source != null)
        {
            try { source.HandleEvent(type, eventRef); }
            catch { /* Never let an exception cross a native callback. */ }
        }
        return eventRef;
    }

    private void HandleEvent(uint type, IntPtr eventRef)
    {
        var onInput = _onInput;
        if (onInput == null) return;

        switch (type)
        {
            case CGEventTypeKeyDown:
            {
                long keyCode = CGEventGetIntegerValueField(eventRef, CGKeyboardEventKeycode);
                onInput(new RawInputEvent(InputEventKind.Key, MacKeyNames.FromKeyCode(keyCode)));
                break;
            }
            case CGEventTypeLeftMouseDown:
                onInput(new RawInputEvent(InputEventKind.MouseButton, "Left"));
                break;
            case CGEventTypeRightMouseDown:
                onInput(new RawInputEvent(InputEventKind.MouseButton, "Right"));
                break;
            case CGEventTypeOtherMouseDown:
            {
                long button = CGEventGetIntegerValueField(eventRef, CGMouseEventButtonNumber);
                string name = button switch
                {
                    2 => "Middle",
                    3 => "X1",
                    4 => "X2",
                    _ => "",
                };
                if (name.Length > 0) onInput(new RawInputEvent(InputEventKind.MouseButton, name));
                break;
            }
            case CGEventTypeScrollWheel:
            {
                long dy = CGEventGetIntegerValueField(eventRef, CGScrollWheelEventDeltaAxis1);
                long dx = CGEventGetIntegerValueField(eventRef, CGScrollWheelEventDeltaAxis2);
                if (dy != 0) onInput(new RawInputEvent(InputEventKind.WheelVertical, "Wheel", (int)Math.Clamp(dy, -100, 100) * 120));
                if (dx != 0) onInput(new RawInputEvent(InputEventKind.WheelHorizontal, "WheelH", (int)Math.Clamp(dx, -100, 100) * 120));
                break;
            }
        }
    }

    public void Dispose()
    {
        _stopping = true;
        try
        {
            if (_runLoop != IntPtr.Zero) CFRunLoopStop(_runLoop);
        }
        catch
        {
            // Run loop may already be gone.
        }
        try { _thread?.Join(300); } catch { }
        if (ReferenceEquals(s_current, this)) s_current = null;
    }
}

/// <summary>macOS lock/display sleep state via CoreGraphics session dictionary and display APIs.</summary>
internal sealed class MacSystemState : ISystemStateProvider
{
    private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const uint CFStringEncodingUtf8 = 0x08000100;

    [DllImport(CoreGraphics)]
    private static extern IntPtr CGSessionCopyCurrentDictionary();

    [DllImport(CoreGraphics)]
    private static extern uint CGMainDisplayID();

    [DllImport(CoreGraphics)]
    private static extern uint CGDisplayIsAsleep(uint display);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFStringCreateWithCString(IntPtr allocator, string value, uint encoding);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFDictionaryGetValue(IntPtr dictionary, IntPtr key);

    [DllImport(CoreFoundation)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool CFBooleanGetValue(IntPtr value);

    [DllImport(CoreFoundation)]
    private static extern void CFRelease(IntPtr cf);

    private DateTime _lastLockCheck = DateTime.MinValue;
    private bool _lastLocked;

    public bool IsLocked()
    {
        if (!OperatingSystem.IsMacOS()) return false;
        var now = DateTime.Now;
        if ((now - _lastLockCheck).TotalSeconds < 2.0) return _lastLocked;
        _lastLockCheck = now;
        _lastLocked = QueryLocked();
        return _lastLocked;
    }

    private static bool QueryLocked()
    {
        IntPtr dict = IntPtr.Zero;
        try
        {
            dict = CGSessionCopyCurrentDictionary();
            if (dict == IntPtr.Zero) return false;

            // Different macOS versions expose the key with or without the k prefix.
            if (GetBool(dict, "CGSSessionScreenIsLocked")) return true;
            if (GetBool(dict, "kCGSSessionScreenIsLocked")) return true;
            return false;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (dict != IntPtr.Zero) CFRelease(dict);
        }
    }

    private static bool GetBool(IntPtr dict, string key)
    {
        IntPtr keyRef = CFStringCreateWithCString(IntPtr.Zero, key, CFStringEncodingUtf8);
        if (keyRef == IntPtr.Zero) return false;
        try
        {
            IntPtr value = CFDictionaryGetValue(dict, keyRef);
            return value != IntPtr.Zero && CFBooleanGetValue(value);
        }
        finally
        {
            CFRelease(keyRef);
        }
    }

    public bool IsDisplayOn()
    {
        if (!OperatingSystem.IsMacOS()) return true;
        try
        {
            uint display = CGMainDisplayID();
            return CGDisplayIsAsleep(display) == 0;
        }
        catch
        {
            return true;
        }
    }
}