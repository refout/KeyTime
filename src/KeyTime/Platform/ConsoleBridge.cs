using System.Text;
#if WINDOWS
using KeyTime.Interop;
#endif

namespace KeyTime.Platform;

public static class ConsoleBridge
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

#if WINDOWS
    /// <summary>
    /// WinExe starts without a console. Attach to the parent terminal when our stdout/stderr are
    /// not redirected, or allocate a fresh console when launched from Explorer. Redirected
    /// stdout/stderr (pipes, files, CI logs) are left untouched.
    /// </summary>
    public static bool EnsureConsole(bool allocateIfMissing)
    {
        IntPtr outHandle = NativeMethods.GetStdHandle(NativeMethods.STD_OUTPUT_HANDLE);
        IntPtr errHandle = NativeMethods.GetStdHandle(NativeMethods.STD_ERROR_HANDLE);
        bool outRedirected = IsRedirected(outHandle);
        bool errRedirected = IsRedirected(errHandle);

        bool attached = NativeMethods.GetConsoleWindow() != IntPtr.Zero;
        if (!attached && (!outRedirected || !errRedirected))
        {
            if (NativeMethods.AttachConsole(NativeMethods.ATTACH_PARENT_PROCESS))
            {
                attached = true;
            }
            else if (allocateIfMissing && NativeMethods.AllocConsole())
            {
                attached = true;
            }
        }

        if (attached)
        {
            try
            {
                if (!outRedirected)
                {
                    var stdout = Console.OpenStandardOutput();
                    Console.SetOut(new StreamWriter(stdout, Utf8NoBom, 4096) { AutoFlush = true });
                }
            }
            catch
            {
                // Keep the inherited writer if reopening fails.
            }

            try
            {
                if (!errRedirected)
                {
                    var stderr = Console.OpenStandardError();
                    Console.SetError(new StreamWriter(stderr, Utf8NoBom, 4096) { AutoFlush = true });
                }
            }
            catch
            {
                // Keep the inherited writer if reopening fails.
            }
        }

        try
        {
            Console.OutputEncoding = Utf8NoBom;
        }
        catch
        {
            // Output encoding cannot always be changed for disconnected/redirected handles.
        }

        return attached;
    }

    public static void EnableVirtualTerminal()
    {
        try
        {
            IntPtr outHandle = NativeMethods.GetStdHandle(NativeMethods.STD_OUTPUT_HANDLE);
            if (NativeMethods.GetConsoleMode(outHandle, out uint outMode))
            {
                NativeMethods.SetConsoleMode(outHandle, outMode | NativeMethods.ENABLE_VIRTUAL_TERMINAL_PROCESSING);
            }
        }
        catch
        {
            // VT output processing is best-effort; old conhost hosts may ignore it.
        }

        try
        {
            // Keep ENABLE_VIRTUAL_TERMINAL_INPUT OFF. When enabled, conhost/Windows Terminal
            // turns arrow keys into raw ESC sequences, so Console.ReadKey returns Key=None and
            // KeyChar='['/']'/letters instead of LeftArrow/RightArrow etc. Clearing the flag
            // guarantees normal KEY_EVENT_RECORDs for ReadKey. Output VT processing is unaffected.
            IntPtr inHandle = NativeMethods.GetStdHandle(NativeMethods.STD_INPUT_HANDLE);
            if (NativeMethods.GetConsoleMode(inHandle, out uint inMode))
            {
                // Also disable QuickEdit so clicking/dragging in the window cannot enter selection
                // mode (which prefixes the title with "选择" and freezes TUI rendering).
                inMode &= ~NativeMethods.ENABLE_VIRTUAL_TERMINAL_INPUT;
                inMode |= NativeMethods.ENABLE_EXTENDED_FLAGS;
                inMode &= ~NativeMethods.ENABLE_QUICK_EDIT_MODE;
                NativeMethods.SetConsoleMode(inHandle, inMode);
            }
        }
        catch
        {
            // Input mode change is best-effort.
        }
    }

    public static (int Width, int Height) GetSize(int fallbackWidth = 100, int fallbackHeight = 30)
    {
        try
        {
            int w = Console.WindowWidth;
            int h = Console.WindowHeight;
            if (w > 0 && h > 0) return (w, h);
        }
        catch
        {
            // No console attached.
        }
        return (fallbackWidth, fallbackHeight);
    }

    private static bool IsRedirected(IntPtr handle)
    {
        if (handle == IntPtr.Zero || handle == new IntPtr(-1)) return false;
        uint type = NativeMethods.GetFileType(handle);
        return type == 1 || type == 3; // FILE_TYPE_DISK or FILE_TYPE_PIPE
    }
#else
    public static bool EnsureConsole(bool allocateIfMissing)
    {
        try
        {
            Console.OutputEncoding = Utf8NoBom;
        }
        catch
        {
            // Encoding may be fixed for redirected/invalid handles.
        }
        return true;
    }

    public static void EnableVirtualTerminal()
    {
        // Unix terminals are ANSI/VT native. Raw key handling is provided by System.Console.
    }

    public static (int Width, int Height) GetSize(int fallbackWidth = 100, int fallbackHeight = 30)
    {
        try
        {
            int w = Console.WindowWidth;
            int h = Console.WindowHeight;
            if (w > 0 && h > 0) return (w, h);
        }
        catch
        {
            // No controlling terminal.
        }

        if (int.TryParse(Environment.GetEnvironmentVariable("COLUMNS"), out int cw) && cw > 0 &&
            int.TryParse(Environment.GetEnvironmentVariable("LINES"), out int ch) && ch > 0)
        {
            return (cw, ch);
        }
        return (fallbackWidth, fallbackHeight);
    }
#endif
}