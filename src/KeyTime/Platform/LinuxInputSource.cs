using System.Buffers.Binary;
using KeyTime.Core;

namespace KeyTime.Platform;

/// <summary>
/// Linux global input capture by reading /dev/input/event* (evdev). Works under both X11 and
/// Wayland because it reads the kernel input events directly. Requires read permission on the
/// event devices (normally membership in the "input" group or a udev rule).
/// </summary>
internal sealed class LinuxInputSource : IInputSource
{
    private const ushort EV_KEY = 1;
    private const ushort EV_REL = 2;
    private const ushort REL_HWHEEL = 6;
    private const ushort REL_WHEEL = 8;

    private const ushort BTN_LEFT = 0x110;
    private const ushort BTN_RIGHT = 0x111;
    private const ushort BTN_MIDDLE = 0x112;
    private const ushort BTN_SIDE = 0x113;
    private const ushort BTN_EXTRA = 0x114;

    private readonly List<FileStream> _streams = new();
    private readonly List<Thread> _threads = new();
    private volatile bool _stopping;
    private Action<RawInputEvent>? _onInput;

    public string Status { get; private set; } = "not started";

    public bool Start(Action<RawInputEvent> onInput, Action<string> log)
    {
        _onInput = onInput;

        if (!OperatingSystem.IsLinux())
        {
            Status = "unsupported";
            return false;
        }

        const string inputDir = "/dev/input";
        if (!Directory.Exists(inputDir))
        {
            Status = "no /dev/input";
            log("linux evdev: /dev/input not found; input capture disabled");
            return false;
        }

        string[] devices;
        try
        {
            devices = Directory.GetFiles(inputDir, "event*");
        }
        catch (Exception ex)
        {
            Status = "cannot list /dev/input";
            log("linux evdev: cannot list /dev/input: " + ex.Message);
            return false;
        }

        Array.Sort(devices, StringComparer.Ordinal);

        foreach (string device in devices)
        {
            try
            {
                var fs = new FileStream(device, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 4096, FileOptions.None);
                _streams.Add(fs);
                var thread = new Thread(() => ReadLoop(fs)) { IsBackground = true, Name = "evdev " + Path.GetFileName(device) };
                _threads.Add(thread);
            }
            catch
            {
                // Permission denied or a transient device; try the remaining ones.
            }
        }

        if (_streams.Count == 0)
        {
            Status = "no readable evdev devices";
            log("linux evdev: no readable /dev/input/event* devices; add the user to the 'input' group (or grant read access via udev) and re-login");
            return false;
        }

        foreach (var thread in _threads) thread.Start();
        Status = $"{_streams.Count} evdev device(s)";
        log($"linux evdev: reading {_streams.Count} device(s)");
        return true;
    }

    private void ReadLoop(FileStream stream)
    {
        // struct input_event on 64-bit Linux: timeval (16 bytes) + type u16 + code u16 + value s32 = 24 bytes.
        byte[] buffer = new byte[24];
        try
        {
            while (!_stopping)
            {
                int read = 0;
                while (read < buffer.Length)
                {
                    int n = stream.Read(buffer, read, buffer.Length - read);
                    if (n <= 0) return;
                    read += n;
                }

                ushort type = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(16, 2));
                ushort code = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(18, 2));
                int value = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(20, 4));
                HandleEvent(type, code, value);
            }
        }
        catch
        {
            // Device removed or stream disposed during shutdown.
        }
    }

    private void HandleEvent(ushort type, ushort code, int value)
    {
        var onInput = _onInput;
        if (onInput == null) return;

        if (type == EV_KEY)
        {
            if (value == 0) return; // key release; value 1 = press, 2 = auto-repeat

            switch (code)
            {
                case BTN_LEFT: onInput(new RawInputEvent(InputEventKind.MouseButton, "Left")); return;
                case BTN_RIGHT: onInput(new RawInputEvent(InputEventKind.MouseButton, "Right")); return;
                case BTN_MIDDLE: onInput(new RawInputEvent(InputEventKind.MouseButton, "Middle")); return;
                case BTN_SIDE: onInput(new RawInputEvent(InputEventKind.MouseButton, "X1")); return;
                case BTN_EXTRA: onInput(new RawInputEvent(InputEventKind.MouseButton, "X2")); return;
            }

            if (code < 0x100)
            {
                onInput(new RawInputEvent(InputEventKind.Key, LinuxKeyNames.FromCode((ushort)code)));
            }
            return;
        }

        if (type == EV_REL)
        {
            if (code == REL_WHEEL && value != 0)
            {
                onInput(new RawInputEvent(InputEventKind.WheelVertical, "Wheel", value * 120));
            }
            else if (code == REL_HWHEEL && value != 0)
            {
                onInput(new RawInputEvent(InputEventKind.WheelHorizontal, "WheelH", value * 120));
            }
        }
    }

    public void Dispose()
    {
        _stopping = true;
        var streams = _streams.ToArray();
        _streams.Clear();
        if (streams.Length == 0) return;

        // Closing an evdev fd can wait for a blocking read on some kernels, so close on a
        // throwaway background thread; the daemon process is exiting anyway.
        var closer = new Thread(() =>
        {
            foreach (var fs in streams)
            {
                try { fs.Dispose(); } catch { }
            }
        })
        { IsBackground = true, Name = "evdev-close" };
        closer.Start();
    }
}